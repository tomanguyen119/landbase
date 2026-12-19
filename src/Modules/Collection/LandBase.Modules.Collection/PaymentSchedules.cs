using Dapper;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Collection;

public sealed record InstallmentDto(long Id, short SeqNo, string InstallmentName, string Component, string TriggerType, long? SourceDepositId,
    DateOnly? DueDate, short GraceDays, decimal AmountDue, decimal AmountPaid, decimal AmountWaived, decimal Outstanding, string Status, DateTime? PaidAt,
    string? DueTermText, DateOnly? SupersededOn = null);
/// <param name="PaymentMethodName">Payment method of the signed contract (ADR-089), copied at signing.</param>
/// <param name="PenaltyPolicyId">Late-penalty policy version copied from the payment method at signing (ADR-089); null = the general policy applies.</param>
public sealed record ScheduleDto(long Id, string ScheduleNo, long TransactionId, long ProjectId, string ScheduleKind, int VersionNo, bool IsCurrent,
    decimal TotalAmount, decimal TotalPaid, string Status, string? CloseReason, DateTime CreatedAt, IReadOnlyList<InstallmentDto> Installments,
    long? PaymentPlanTemplateId = null, string? PaymentMethodName = null, long? PenaltyPolicyId = null, int? PenaltyPolicyVersionNo = null,
    long? AmendedFromScheduleId = null, DateOnly? AmendmentEffectiveDate = null);

/// <summary>
/// Payment schedules of M12 (03 §3.7–3.8, ADR-019). Slice 1 has deposit schedules only: created by M09 with the deposit (one installment,
/// component DEPOSIT, due on the deposit's due date), closed when the transaction ends without money. Amounts paid change only through
/// col.usp_AllocateReceipt.
/// </summary>
public sealed class PaymentScheduleService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IAuditLog audit, IClock clock)
    : RepositoryBase(db), IPaymentSchedules
{
    public const string Entity = "col.PaymentSchedule";

    public async Task<long> CreateDepositScheduleAsync(DepositScheduleRequest r, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("A schedule is created inside the caller's transaction.");
        if (r.Amount <= 0) throw ValidationException.For("amount", "Số tiền cọc phải lớn hơn 0.");
        var no = $"LT{await ScalarAsync<long>("SELECT NEXT VALUE FOR col.ScheduleNo;"):00000000}";
        var id = await ScalarAsync<long>("""
            INSERT INTO col.PaymentSchedule (TenantId, LegalEntityId, ScheduleNo, TransactionId, ProjectId, SubdivisionId, SalesUserId, ScheduleKind, VersionNo,
                IsCurrent, TotalAmount, Status, CreatedBy)
            OUTPUT INSERTED.Id
            VALUES (@TenantId, @LegalEntityId, @no, @TransactionId, @ProjectId, @SubdivisionId, @SalesUserId, 'DEPOSIT', 1, 1, @Amount, 'ACTIVE', @UserId);
            """, new { me.TenantId, r.LegalEntityId, no, r.TransactionId, r.ProjectId, r.SubdivisionId, r.SalesUserId, r.Amount, me.UserId });
        var status = r.DueDate <= clock.BusinessToday ? "DUE" : "NOT_DUE";
        await ExecAsync("""
            INSERT INTO col.Installment (TenantId, LegalEntityId, ScheduleId, TransactionId, ProjectId, SeqNo, InstallmentName, Component, TriggerType,
                SourceDepositId, DueDate, GraceDays, AmountDue, Status, CreatedBy)
            VALUES (@TenantId, @LegalEntityId, @id, @TransactionId, @ProjectId, 1, @name, 'DEPOSIT', 'ON_DEPOSIT', @DepositId, @DueDate, 0, @Amount, @status,
                @UserId);
            """, new { me.TenantId, r.LegalEntityId, id, r.TransactionId, r.ProjectId, name = $"Tiền đặt cọc {r.DepositNo}", r.DepositId, r.DueDate, r.Amount,
            status, me.UserId });
        await audit.WriteAsync("CREATE", Entity, id, after: new { no, r.TransactionId, kind = "DEPOSIT", r.DepositId, r.Amount, r.DueDate },
            legalEntityId: r.LegalEntityId, ct: ct);
        return id;
    }

    public async Task<int> SetHandoverDueDatesAsync(long transactionId, DateOnly handoverDate, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("Due dates are set inside the caller's transaction.");
        var today = clock.BusinessToday;
        var rows = (await QueryAsync<(long Id, long LegalEntityId)>("""
            SELECT i.Id, i.LegalEntityId FROM col.Installment i WITH (UPDLOCK, ROWLOCK) JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId
            WHERE s.TransactionId = @transactionId AND s.IsCurrent = 1 AND s.Status = 'ACTIVE' AND s.IsDeleted = 0 AND i.IsDeleted = 0
              AND i.TriggerType = 'ON_HANDOVER' AND i.DueDate IS NULL AND i.Status IN ('NOT_DUE','DUE','PARTIALLY_PAID','OVERDUE');
            """, new { transactionId })).ToList();
        if (rows.Count == 0) return 0;
        await ExecAsync("""
            UPDATE col.Installment SET DueDate = @handoverDate,
                Status = CASE WHEN AmountPaid > 0 THEN 'PARTIALLY_PAID'
                              WHEN @handoverDate > @today THEN 'NOT_DUE'
                              WHEN @today > DATEADD(DAY, GraceDays, @handoverDate) THEN 'OVERDUE'
                              ELSE 'DUE' END,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE Id IN @ids;
            """, new { handoverDate, today, me.UserId, ids = rows.Select(r => r.Id).ToList() });
        foreach (var r in rows)
            await audit.WriteAsync("DUE_DATE_SET", "col.Installment", r.Id, after: new { DueDate = handoverDate, reason = "ON_HANDOVER" },
                legalEntityId: r.LegalEntityId, ct: ct);
        return rows.Count;
    }

    public async Task<int> SetMilestoneDueDatesAsync(long projectId, long? subdivisionId, string milestoneCode, DateOnly dueDate, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("Due dates are set inside the caller's transaction.");
        var today = clock.BusinessToday;
        var rows = (await QueryAsync<(long Id, long LegalEntityId)>("""
            SELECT i.Id, i.LegalEntityId FROM col.Installment i WITH (UPDLOCK, ROWLOCK) JOIN col.PaymentSchedule s ON s.Id = i.ScheduleId
            WHERE s.ProjectId = @projectId AND (@subdivisionId IS NULL OR s.SubdivisionId = @subdivisionId) AND s.ScheduleKind = 'CONTRACT'
              AND s.IsCurrent = 1 AND s.Status = 'ACTIVE' AND s.IsDeleted = 0 AND i.IsDeleted = 0
              AND i.TriggerType = 'MILESTONE' AND i.MilestoneCode = @milestoneCode AND i.DueDate IS NULL
              AND i.Status IN ('NOT_DUE','DUE','PARTIALLY_PAID','OVERDUE');
            """, new { projectId, subdivisionId, milestoneCode })).ToList();
        if (rows.Count == 0) return 0;
        await ExecAsync("""
            UPDATE col.Installment SET DueDate = @dueDate,
                Status = CASE WHEN AmountPaid > 0 THEN 'PARTIALLY_PAID'
                              WHEN @dueDate > @today THEN 'NOT_DUE'
                              WHEN @today > DATEADD(DAY, GraceDays, @dueDate) THEN 'OVERDUE'
                              ELSE 'DUE' END,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE Id IN @ids;
            """, new { dueDate, today, me.UserId, ids = rows.Select(r => r.Id).ToList() });
        foreach (var r in rows)
            await audit.WriteAsync("DUE_DATE_SET", "col.Installment", r.Id, after: new { DueDate = dueDate, reason = "MILESTONE", milestoneCode },
                legalEntityId: r.LegalEntityId, ct: ct);
        return rows.Count;
    }

    public async Task CloseForTransactionAsync(long transactionId, string reason, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("A schedule is closed inside the caller's transaction.");
        var s = await FirstAsync<(long Id, long LegalEntityId, string Status)>("""
            SELECT Id, LegalEntityId, Status FROM col.PaymentSchedule WITH (UPDLOCK, ROWLOCK)
            WHERE TransactionId = @transactionId AND IsCurrent = 1 AND IsDeleted = 0;
            """, new { transactionId });
        if (s == default) return;
        if (await ScalarAsync<decimal>("SELECT ISNULL(SUM(AmountPaid), 0) FROM col.Installment WHERE ScheduleId = @Id;", new { s.Id }) > 0)
            throw new BusinessRuleException("COL_SCHEDULE_HAS_MONEY", "Lịch thanh toán đã có tiền thu – đóng lịch cần hoàn tiền / chuyển tiền (lát sau).");
        var why = reason.Length > 1000 ? reason[..1000] : reason;
        await ExecAsync("""
            UPDATE col.Installment SET Status = 'CANCELLED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE ScheduleId = @Id AND Status IN ('NOT_DUE','DUE','OVERDUE');
            UPDATE col.PaymentSchedule SET Status = 'CLOSED', IsCurrent = 0, CloseReason = @why, ClosedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                UpdatedBy = @UserId
            WHERE Id = @Id;
            """, new { s.Id, why, me.UserId });
        await audit.WriteAsync("CLOSE", Entity, s.Id, before: new { s.Status }, after: new { Status = "CLOSED", reason = why }, legalEntityId: s.LegalEntityId, ct: ct);
    }

    public async Task<long> ReplaceWithContractScheduleAsync(ContractScheduleReplacement r, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("A schedule is replaced inside the caller's transaction.");
        if (r.Lines.Any(l => l.AmountDue < 0)) throw ValidationException.For("lines", "Số tiền một đợt không được âm.");
        var old = await FirstAsync<(long Id, string ScheduleKind, int VersionNo, string Status)>("""
            SELECT Id, ScheduleKind, VersionNo, Status FROM col.PaymentSchedule WITH (UPDLOCK, ROWLOCK)
            WHERE TransactionId = @TransactionId AND IsCurrent = 1 AND IsDeleted = 0;
            """, new { r.TransactionId });
        if (old != default && old.ScheduleKind != "DEPOSIT")
            throw new BusinessRuleException("COL_SCHEDULE_NOT_DEPOSIT", "Giao dịch đã có lịch thanh toán theo hợp đồng.");
        decimal depositPaid = 0;
        if (old != default)
        {
            if (await ScalarAsync<int>("""
                    SELECT COUNT(*) FROM col.Installment WHERE ScheduleId = @Id AND IsDeleted = 0 AND Status NOT IN ('PAID','CANCELLED');
                    """, new { old.Id }) > 0)
                throw new BusinessRuleException("COL_DEPOSIT_NOT_PAID", "Tiền đặt cọc chưa thu đủ – chưa thể chuyển sang lịch thanh toán theo hợp đồng.");
            depositPaid = await ScalarAsync<decimal>(
                "SELECT ISNULL(SUM(AmountPaid), 0) FROM col.Installment WHERE ScheduleId = @Id AND IsDeleted = 0 AND Status = 'PAID';", new { old.Id });
        }
        var lines = r.Lines.Where(l => l.AmountDue > 0).ToList();
        if (lines.Any(l => l.DueTermText is { Length: > 500 })) throw ValidationException.For("lines", "Điều kiện đến hạn tối đa 500 ký tự.");
        // ADR-089: the penalty policy of the signed payment method is copied with its version (same legal entity; entity-wide or this project).
        var penaltyVersion = await PenaltyVersionAsync(r.PenaltyPolicyId, r.LegalEntityId, r.ProjectId);
        var methodName = r.PaymentMethodName is { Length: > 255 } mn ? mn[..255] : r.PaymentMethodName;
        var total = lines.Sum(l => l.AmountDue) + depositPaid;
        if (total <= 0) throw ValidationException.For("lines", "Lịch thanh toán theo hợp đồng không có số tiền.");
        var reason = $"Thay bằng lịch thanh toán theo hợp đồng {r.ContractNo}";
        if (old != default)
            await ExecAsync("""
                UPDATE col.PaymentSchedule SET Status = 'SUPERSEDED', IsCurrent = 0, CloseReason = @reason, ClosedAt = SYSUTCDATETIME(),
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @Id;
                """, new { old.Id, reason, me.UserId });
        var no = $"LT{await ScalarAsync<long>("SELECT NEXT VALUE FOR col.ScheduleNo;"):00000000}";
        var id = await ScalarAsync<long>("""
            INSERT INTO col.PaymentSchedule (TenantId, LegalEntityId, ScheduleNo, TransactionId, ProjectId, SubdivisionId, SalesUserId, ContractId, ScheduleKind,
                VersionNo, IsCurrent, TotalAmount, Status, PaymentPlanTemplateId, PaymentMethodName, PenaltyPolicyId, PenaltyPolicyVersionNo, CreatedBy)
            OUTPUT INSERTED.Id
            VALUES (@TenantId, @LegalEntityId, @no, @TransactionId, @ProjectId, @SubdivisionId, @SalesUserId, @ContractId, 'CONTRACT', @version, 1, @total,
                'ACTIVE', @PaymentPlanTemplateId, @methodName, @PenaltyPolicyId, @penaltyVersion, @UserId);
            """, new { me.TenantId, r.LegalEntityId, no, r.TransactionId, r.ProjectId, r.SubdivisionId, r.SalesUserId, r.ContractId,
            version = old == default ? 1 : old.VersionNo + 1, total, r.PaymentPlanTemplateId, methodName, r.PenaltyPolicyId, penaltyVersion, me.UserId });
        await InsertLinesAsync(id, r.LegalEntityId, r.TransactionId, r.ProjectId, lines);
        if (old != default)
            await ExecAsync("EXEC col.usp_MoveDepositInstallments @FromScheduleId = @from, @ToScheduleId = @id, @UserId = @UserId, @Reason = @reason;",
                new { from = old.Id, id, me.UserId, reason });
        await audit.WriteAsync("CREATE", Entity, id, after: new { no, r.TransactionId, kind = "CONTRACT", r.ContractId, total, lines = lines.Count,
            supersededScheduleId = old == default ? (long?)null : old.Id, depositPaid, r.PaymentPlanTemplateId, r.PenaltyPolicyId, penaltyVersion },
            legalEntityId: r.LegalEntityId, ct: ct);
        return id;
    }

    public async Task<long> AmendContractScheduleAsync(ContractScheduleAmendment r, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("A schedule is amended inside the caller's transaction.");
        var old = await FirstAsync<(long Id, string ScheduleKind, int VersionNo, string Status, long? ContractId, long SubdivisionId, long SalesUserId)>("""
            SELECT Id, ScheduleKind, VersionNo, Status, ContractId, SubdivisionId, SalesUserId FROM col.PaymentSchedule WITH (UPDLOCK, ROWLOCK)
            WHERE TransactionId = @TransactionId AND IsCurrent = 1 AND IsDeleted = 0;
            """, new { r.TransactionId });
        if (old == default || old.ScheduleKind != "CONTRACT" || old.Status != "ACTIVE" || old.ContractId != r.ContractId)
            throw new BusinessRuleException("COL_SCHEDULE_NOT_CONTRACT", "Giao dịch chưa có lịch thanh toán theo hợp đồng đang hiệu lực.");
        if (r.Lines.Any(l => l.AmountDue < 0)) throw ValidationException.For("lines", "Số tiền một đợt không được âm.");
        var lines = r.Lines.Where(l => l.AmountDue > 0).ToList();
        if (lines.Any(l => l.DueTermText is { Length: > 500 })) throw ValidationException.For("lines", "Điều kiện đến hạn tối đa 500 ký tự.");
        var money = await FirstAsync<(decimal Credit, short MaxSeq)>("""
            SELECT ISNULL(SUM(AmountPaid + AmountWaived), 0) AS Credit, CAST(ISNULL(MAX(SeqNo), 0) AS smallint) AS MaxSeq
            FROM col.Installment WHERE ScheduleId = @Id AND IsDeleted = 0 AND (AmountPaid > 0 OR AmountWaived > 0);
            """, new { old.Id });
        if (lines.Any(l => l.SeqNo <= money.MaxSeq) || lines.Select(l => l.SeqNo).Distinct().Count() != lines.Count)
            throw ValidationException.For("lines", "Các đợt mới phải đánh số sau các đợt đã có tiền.");
        var penaltyVersion = await PenaltyVersionAsync(r.PenaltyPolicyId, r.LegalEntityId, r.ProjectId);
        var methodName = r.PaymentMethodName is { Length: > 255 } mn ? mn[..255] : r.PaymentMethodName;
        var total = lines.Sum(l => l.AmountDue) + money.Credit;
        if (total <= 0) throw ValidationException.For("lines", "Lịch thanh toán theo phụ lục không có số tiền.");
        var reason = $"Thay bằng lịch theo phụ lục đổi phương thức thanh toán {r.ChangeNo} (hiệu lực {r.EffectiveDate:dd/MM/yyyy})";
        await ExecAsync("""
            UPDATE col.PaymentSchedule SET Status = 'SUPERSEDED', IsCurrent = 0, CloseReason = @reason, ClosedAt = SYSUTCDATETIME(),
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE Id = @Id;
            """, new { old.Id, reason, me.UserId });
        var no = $"LT{await ScalarAsync<long>("SELECT NEXT VALUE FOR col.ScheduleNo;"):00000000}";
        var id = await ScalarAsync<long>("""
            INSERT INTO col.PaymentSchedule (TenantId, LegalEntityId, ScheduleNo, TransactionId, ProjectId, SubdivisionId, SalesUserId, ContractId, ScheduleKind,
                VersionNo, IsCurrent, TotalAmount, Status, PaymentPlanTemplateId, PaymentMethodName, PenaltyPolicyId, PenaltyPolicyVersionNo,
                AmendedFromScheduleId, AmendmentEffectiveDate, CreatedBy)
            OUTPUT INSERTED.Id
            VALUES (@TenantId, @LegalEntityId, @no, @TransactionId, @ProjectId, @SubdivisionId, @SalesUserId, @ContractId, 'CONTRACT', @version, 1, @total,
                'ACTIVE', @PaymentPlanTemplateId, @methodName, @PenaltyPolicyId, @penaltyVersion, @from, @EffectiveDate, @UserId);
            """, new { me.TenantId, r.LegalEntityId, no, r.TransactionId, r.ProjectId, old.SubdivisionId, old.SalesUserId, r.ContractId,
            version = old.VersionNo + 1, total, r.PaymentPlanTemplateId, methodName, r.PenaltyPolicyId, penaltyVersion, from = old.Id, r.EffectiveDate,
            me.UserId });
        await InsertLinesAsync(id, r.LegalEntityId, r.TransactionId, r.ProjectId, lines);
        await ExecAsync("EXEC col.usp_SupersedeForAmendment @FromScheduleId = @from, @ToScheduleId = @id, @EffectiveDate = @EffectiveDate, @UserId = @UserId;",
            new { from = old.Id, id, r.EffectiveDate, me.UserId });
        await audit.WriteAsync("AMEND", Entity, id, after: new { no, r.TransactionId, kind = "CONTRACT", r.ContractId, r.ChangeNo, r.EffectiveDate, total,
            carriedMoney = money.Credit, lines = lines.Count, supersededScheduleId = old.Id, r.PaymentPlanTemplateId, r.PenaltyPolicyId, penaltyVersion },
            legalEntityId: r.LegalEntityId, ct: ct);
        return id;
    }

    /// <summary>
    /// ADR-089: the penalty policy of the payment method is copied with its version – same legal entity, entity-wide or this project. Its status
    /// and dates are deliberately not checked: a policy retired or expired before drafting / signing does not block (BQ-183), and once signed the
    /// copied version applies for good (BQ-184).
    /// </summary>
    private async Task<int?> PenaltyVersionAsync(long? penaltyPolicyId, long legalEntityId, long projectId)
    {
        if (penaltyPolicyId is not { } pid) return null;
        var p = await FirstAsync<(long LegalEntityId, long? ProjectId, int VersionNo)>(
            "SELECT LegalEntityId, ProjectId, VersionNo FROM col.PenaltyPolicy WHERE Id = @pid AND IsDeleted = 0;", new { pid });
        if (p == default || p.LegalEntityId != legalEntityId || p.ProjectId is { } pp && pp != projectId)
            throw new BusinessRuleException("COL_PENALTY_POLICY_NOT_USABLE",
                "Chính sách phạt của phương thức thanh toán không thuộc pháp nhân / dự án của hợp đồng.");
        return p.VersionNo;
    }

    private async Task InsertLinesAsync(long scheduleId, long legalEntityId, long transactionId, long projectId, IEnumerable<ContractScheduleLine> lines)
    {
        var today = clock.BusinessToday;
        foreach (var l in lines)
        {
            var status = l.DueDate is not { } due ? "NOT_DUE" : due.AddDays(l.GraceDays) < today ? "OVERDUE" : due <= today ? "DUE" : "NOT_DUE";
            await ExecAsync("""
                INSERT INTO col.Installment (TenantId, LegalEntityId, ScheduleId, TransactionId, ProjectId, SeqNo, InstallmentName, Component, TriggerType,
                    MilestoneCode, DueDate, GraceDays, AmountDue, PrincipalExVat, VatAmount, Status, DueTermText, CreatedBy)
                VALUES (@TenantId, @legalEntityId, @scheduleId, @transactionId, @projectId, @SeqNo, @Name, @Component, @TriggerType, @MilestoneCode, @DueDate,
                    @GraceDays, @AmountDue, @PrincipalExVat, @VatAmount, @status, @DueTermText, @UserId);
                """, new { me.TenantId, legalEntityId, scheduleId, transactionId, projectId, l.SeqNo, l.Name, l.Component, l.TriggerType, l.MilestoneCode,
                l.DueDate, l.GraceDays, l.AmountDue, l.PrincipalExVat, l.VatAmount, status, l.DueTermText, me.UserId });
        }
    }


    /// <summary>One schedule by id (screen context for the assistant, ADR-099): same permission and project scope as the transaction's schedules.</summary>
    public async Task<ScheduleDto> GetScheduleAsync(long scheduleId, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.ScheduleView);
        var transactionId = await FirstAsync<long?>("SELECT TransactionId FROM col.PaymentSchedule WHERE Id = @scheduleId AND IsDeleted = 0;", new { scheduleId })
                            ?? throw new NotFoundException("Lịch thanh toán", scheduleId);
        return (await ForTransactionAsync(transactionId, ct)).FirstOrDefault(s => s.Id == scheduleId) ?? throw new NotFoundException("Lịch thanh toán", scheduleId);
    }

    /// <summary>Schedules of a transaction (current first), with installments.</summary>
    public async Task<IReadOnlyList<ScheduleDto>> ForTransactionAsync(long transactionId, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.ScheduleView);
        var scope = await access.ForPermissionAsync(CollectionPermissions.ScheduleView, ct);
        var rows = (await QueryAsync<ScheduleRow>("""
            SELECT Id, ScheduleNo, TransactionId, ProjectId, ScheduleKind, VersionNo, IsCurrent, TotalAmount, Status, CloseReason, CreatedAt,
                   PaymentPlanTemplateId, PaymentMethodName, PenaltyPolicyId, PenaltyPolicyVersionNo, AmendedFromScheduleId, AmendmentEffectiveDate
            FROM col.PaymentSchedule WHERE TransactionId = @transactionId AND IsDeleted = 0 ORDER BY IsCurrent DESC, Id DESC;
            """, new { transactionId })).Where(x => scope.Allows(x.ProjectId)).ToList();
        if (rows.Count == 0) return [];
        var lines = (await QueryAsync<InstallmentDto>("""
            SELECT Id, SeqNo, InstallmentName, Component, TriggerType, SourceDepositId, DueDate, GraceDays, AmountDue, AmountPaid, AmountWaived,
                   CASE WHEN Status = 'SUPERSEDED' THEN CAST(0 AS decimal(19,4)) ELSE AmountDue - AmountPaid - AmountWaived END AS Outstanding,
                   Status, PaidAt, DueTermText, SupersededOn
            FROM col.Installment WHERE ScheduleId IN @ids AND IsDeleted = 0 ORDER BY SeqNo;
            """, new { ids = rows.Select(x => x.Id).ToArray() })).ToList();
        var bySchedule = (await QueryAsync<(long ScheduleId, long Id)>("SELECT ScheduleId, Id FROM col.Installment WHERE ScheduleId IN @ids;",
            new { ids = rows.Select(x => x.Id).ToArray() })).ToLookup(x => x.ScheduleId, x => x.Id);
        return rows.Select(x =>
        {
            var mine = bySchedule[x.Id].ToHashSet();
            var items = lines.Where(l => mine.Contains(l.Id)).ToList();
            return new ScheduleDto(x.Id, x.ScheduleNo, x.TransactionId, x.ProjectId, x.ScheduleKind, x.VersionNo, x.IsCurrent, x.TotalAmount,
                items.Sum(i => i.AmountPaid), x.Status, x.CloseReason, x.CreatedAt, items, x.PaymentPlanTemplateId, x.PaymentMethodName, x.PenaltyPolicyId,
                x.PenaltyPolicyVersionNo, x.AmendedFromScheduleId, x.AmendmentEffectiveDate);
        }).ToList();
    }

    private sealed record ScheduleRow(long Id, string ScheduleNo, long TransactionId, long ProjectId, string ScheduleKind, int VersionNo, bool IsCurrent,
        decimal TotalAmount, string Status, string? CloseReason, DateTime CreatedAt, long? PaymentPlanTemplateId, string? PaymentMethodName,
        long? PenaltyPolicyId, int? PenaltyPolicyVersionNo, long? AmendedFromScheduleId, DateOnly? AmendmentEffectiveDate);
}

/// <summary>
/// Daily at 00:15 Vietnam time (17:15 UTC): recomputes the date-driven statuses of open installments by 03 §3.8 – NOT_DUE → DUE when the due date has come,
/// DUE / PARTIALLY_PAID → OVERDUE after the grace days. Late interest and dunning are later slices (BQ-18, BQ-68).
/// </summary>
public sealed class InstallmentStatusJob(IDbSession db, IServiceScopeFactory scopes, IClock clock) : IScheduledJob
{
    public const string JobId = "col-installment-status";

    public async Task<string> RunAsync(CancellationToken ct)
    {
        var today = clock.BusinessToday;
        var tenants = (await db.Connection.QueryAsync<long>("""
            SELECT DISTINCT TenantId FROM col.Installment
            WHERE IsDeleted = 0 AND DueDate IS NOT NULL
              AND ((Status = 'NOT_DUE' AND DueDate <= @today) OR (Status IN ('DUE','PARTIALLY_PAID') AND DATEADD(DAY, GraceDays, DueDate) < @today));
            """, new { today })).ToList();
        int due = 0, overdue = 0;
        foreach (var tenant in tenants)
        {
            ct.ThrowIfCancellationRequested();
            var (d, o) = await SystemScopes.ForTenantAsync(scopes, tenant, $"job:{JobId}:{today:yyyyMMdd}", async sp =>
            {
                var session = sp.GetRequiredService<IDbSession>();
                return await session.InTransactionAsync(async () =>
                {
                    var c = session.Connection;
                    var tx = session.Transaction;
                    var a = await c.ExecuteAsync("""
                        UPDATE col.Installment SET Status = CASE WHEN AmountPaid > 0 THEN 'PARTIALLY_PAID' ELSE 'DUE' END, UpdatedAt = SYSUTCDATETIME()
                        WHERE IsDeleted = 0 AND Status = 'NOT_DUE' AND DueDate <= @today AND DATEADD(DAY, GraceDays, DueDate) >= @today;
                        """, new { today }, tx);
                    var b = await c.ExecuteAsync("""
                        UPDATE col.Installment SET Status = 'OVERDUE', UpdatedAt = SYSUTCDATETIME()
                        WHERE IsDeleted = 0 AND Status IN ('NOT_DUE','DUE','PARTIALLY_PAID') AND DueDate IS NOT NULL AND DATEADD(DAY, GraceDays, DueDate) < @today;
                        """, new { today }, tx);
                    return (a, b);
                }, ct: ct);
            });
            due += d;
            overdue += o;
        }
        return $"tenants={tenants.Count} due={due} overdue={overdue}";
    }
}
