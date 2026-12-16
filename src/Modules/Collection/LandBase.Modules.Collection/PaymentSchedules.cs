using Dapper;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Collection;

public sealed record InstallmentDto(long Id, short SeqNo, string InstallmentName, string Component, string TriggerType, long? SourceDepositId,
    DateOnly? DueDate, short GraceDays, decimal AmountDue, decimal AmountPaid, decimal AmountWaived, decimal Outstanding, string Status, DateTime? PaidAt);
public sealed record ScheduleDto(long Id, string ScheduleNo, long TransactionId, long ProjectId, string ScheduleKind, int VersionNo, bool IsCurrent,
    decimal TotalAmount, decimal TotalPaid, string Status, string? CloseReason, DateTime CreatedAt, IReadOnlyList<InstallmentDto> Installments);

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

    /// <summary>Schedules of a transaction (current first), with installments.</summary>
    public async Task<IReadOnlyList<ScheduleDto>> ForTransactionAsync(long transactionId, CancellationToken ct = default)
    {
        permissions.Ensure(CollectionPermissions.ScheduleView);
        var scope = await access.ForPermissionAsync(CollectionPermissions.ScheduleView, ct);
        var rows = (await QueryAsync<ScheduleRow>("""
            SELECT Id, ScheduleNo, TransactionId, ProjectId, ScheduleKind, VersionNo, IsCurrent, TotalAmount, Status, CloseReason, CreatedAt
            FROM col.PaymentSchedule WHERE TransactionId = @transactionId AND IsDeleted = 0 ORDER BY IsCurrent DESC, Id DESC;
            """, new { transactionId })).Where(x => scope.Allows(x.ProjectId)).ToList();
        if (rows.Count == 0) return [];
        var lines = (await QueryAsync<InstallmentDto>("""
            SELECT Id, SeqNo, InstallmentName, Component, TriggerType, SourceDepositId, DueDate, GraceDays, AmountDue, AmountPaid, AmountWaived,
                   AmountDue - AmountPaid - AmountWaived AS Outstanding, Status, PaidAt
            FROM col.Installment WHERE ScheduleId IN @ids AND IsDeleted = 0 ORDER BY SeqNo;
            """, new { ids = rows.Select(x => x.Id).ToArray() })).ToList();
        var bySchedule = (await QueryAsync<(long ScheduleId, long Id)>("SELECT ScheduleId, Id FROM col.Installment WHERE ScheduleId IN @ids;",
            new { ids = rows.Select(x => x.Id).ToArray() })).ToLookup(x => x.ScheduleId, x => x.Id);
        return rows.Select(x =>
        {
            var mine = bySchedule[x.Id].ToHashSet();
            var items = lines.Where(l => mine.Contains(l.Id)).ToList();
            return new ScheduleDto(x.Id, x.ScheduleNo, x.TransactionId, x.ProjectId, x.ScheduleKind, x.VersionNo, x.IsCurrent, x.TotalAmount,
                items.Sum(i => i.AmountPaid), x.Status, x.CloseReason, x.CreatedAt, items);
        }).ToList();
    }

    private sealed record ScheduleRow(long Id, string ScheduleNo, long TransactionId, long ProjectId, string ScheduleKind, int VersionNo, bool IsCurrent,
        decimal TotalAmount, string Status, string? CloseReason, DateTime CreatedAt);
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
