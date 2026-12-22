using System.Text.Json;
using LandBase.Modules.Agency.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Agency.Commission;

public sealed record RecalcRequest(long? PartnerId, DateOnly? From, DateOnly? To);
public sealed record StatementGenerateRequest(long? PartnerId, long? LegalEntityId, DateOnly? PeriodFrom, DateOnly? PeriodTo);
public sealed record StatementAdjustRequest(decimal? Amount, string? Reason, long? TransactionId, string? RowVersion);
public sealed record StatementActionRequest(string? RowVersion, string? Reason = null);
public sealed record StatementPaidRequest(string? RowVersion, string? PaymentReference, DateOnly? PaidDate, string? PaymentMethod = null);
/// <summary>The agency's VAT invoice typed exactly as issued (ADR-080); never corrected by the system.</summary>
public sealed record StatementInvoiceRequest(string? InvoiceNo, string? InvoiceSeries, DateOnly? InvoiceDate, string? LookupCode, decimal? AmountExVat,
    decimal? VatAmount, string? RowVersion);
public sealed record AgencyResponseRequest(string? Note);

public sealed record CommissionLineDto(long Id, long LegalEntityId, long PartnerId, string PartnerName, long? PolicyId, string? PolicyCode, int? PolicyVersionNo,
    long? TransactionId, string? TransactionNo, long? ProjectId, long? PropertyId, string LineType, string? StageKey, string? PeriodKey, decimal Amount,
    decimal? BaseAmount, string Status, DateOnly? EarnedOn, long? StatementId, string? StatementNo, string? Reason, string? ReverseReason, string EvidenceJson,
    DateTime CreatedAt);
/// <summary>
/// Statement total per property unit (null = period bonus / manual adjustment not tied to a unit) – kept for the later cost-deferral step.
/// PropertyCode / ProjectCode are read through the Property and Project module contracts (null when not visible).
/// </summary>
public sealed record StatementUnitTotal(long? PropertyId, long? TransactionId, string? TransactionNo, decimal Amount, int Lines, long? ProjectId = null,
    string? PropertyCode = null, string? ProjectCode = null);
public sealed record CommissionStatementDto(long Id, string StatementNo, long LegalEntityId, long PartnerId, string PartnerName, DateOnly PeriodFrom,
    DateOnly PeriodTo, decimal TotalAmount, int LineCount, string Status, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt,
    string? PaymentReference, DateOnly? PaidDate, string? AgencyResponse, string? AgencyResponseNote, DateTime? AgencyRespondedAt, string? CancelReason,
    long? CreatedBy, DateTime CreatedAt, string RowVersion, IReadOnlyList<CommissionLineDto> Lines, IReadOnlyList<StatementUnitTotal> Units,
    StatementTaxDto? Tax = null);
/// <summary>
/// Tax and accounting block of a statement (ADR-080). <c>MissingParameters</c>: rule codes this payee type needs that have no approved version today
/// ("chưa cấu hình thuế"); <c>PaymentBlockers</c>: why "mark paid" is refused now; <c>AccountingStatus</c>: why no accounting event exists yet.
/// </summary>
public sealed record StatementTaxDto(string? PayeeType, string? PartnerPayeeType, string? InvoiceNo, string? InvoiceSeries, DateOnly? InvoiceDate,
    string? InvoiceLookupCode, decimal? InvoiceAmountExVat, decimal? InvoiceVatAmount, decimal? ExpectedVatAmount, IReadOnlyList<string> InvoiceWarnings,
    decimal? PitBase, decimal? PitRatePct, decimal? PitThreshold, decimal? PitWithheld, string? PitExemptReason, decimal NetPayable, string? PaymentMethod,
    decimal? NetPaid, bool CashOverThreshold, DateTime? ExportedAt, IReadOnlyList<string> MissingParameters, IReadOnlyList<string> PaymentBlockers,
    string? AccountingStatus, IReadOnlyList<CommissionAccountingEventDto> AccountingEvents, decimal? PitEstimated = null, bool PitSplitWarning = false);

/// <summary>
/// Commission lines and statements of M10 (ADR-076). A statement collects the EARNED lines of one partner and legal entity up to the end of the period
/// (earlier lines not stated yet are carried in), plus manual adjustments with a reason; it is submitted to workflow AGENCY_COMMISSION_STATEMENT
/// (approver ≠ author / submitter) and marked PAID by a person who enters the payment reference and date – the system never moves money and never posts.
/// All amounts are before VAT; tax on commission and the accounting treatment are open (BQ-24, BQ-33).
/// </summary>
public sealed partial class CommissionStatementService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access,
    IWorkflowEngine workflow, IAuditLog audit, IClock clock, CommissionEngine engine, IBusinessRules rules, CommissionAccounting accounting,
    CommissionAccountingService accountingQueries, IPropertySalesDirectory properties, IProjectDirectory projects) : RepositoryBase(db)
{
    public const string Entity = "agy.CommissionStatement";
    public static readonly string[] Statuses = ["DRAFT", "SUBMITTED", "APPROVED", "PAID", "CANCELLED"];
    public static readonly string[] LineStatuses = ["PENDING", "EARNED", "IN_STATEMENT", "PAID", "REVERSED"];
    public static readonly string[] LineTypes = ["STAGE", "ADJUSTMENT", "BONUS", "CLAWBACK", "MANUAL"];

    public async Task<RecalcResult> RecalculateAsync(RecalcRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionStatementManage);
        if ((r.From is null) != (r.To is null)) throw ValidationException.For("from", "Nhập cả từ ngày và đến ngày, hoặc bỏ trống cả hai.");
        return await engine.RecalculateAsync(r.PartnerId, r.From, r.To, ct);
    }

    public async Task<PagedResult<CommissionLineDto>> LinesAsync(long? partnerId, long? transactionId, string? status, string? lineType, long? statementId,
        DateOnly? from, DateOnly? to, int page = 1, int pageSize = 100, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionView);
        var scope = await access.ForPermissionAsync(AgencyPermissions.CommissionView, ct);
        page = Math.Max(1, page);
        var size = Math.Clamp(pageSize, 1, 500);
        var prm = new
        {
            partnerId, transactionId, status = Input.OptionalOneOf(status, "status", LineStatuses), lineType = Input.OptionalOneOf(lineType, "lineType", LineTypes),
            statementId, from, to, all = scope.All, projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size,
        };
        const string where = """
            WHERE l.IsDeleted = 0 AND (@all = 1 OR l.ProjectId IS NULL OR l.ProjectId IN @projectIds) AND (@partnerId IS NULL OR l.PartnerId = @partnerId)
              AND (@transactionId IS NULL OR l.TransactionId = @transactionId) AND (@status IS NULL OR l.Status = @status)
              AND (@lineType IS NULL OR l.LineType = @lineType) AND (@statementId IS NULL OR l.StatementId = @statementId)
              AND (@from IS NULL OR l.EarnedOn >= @from) AND (@to IS NULL OR l.EarnedOn <= @to)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM agy.CommissionLine l {where};", prm);
        var rows = await QueryAsync<CommissionLineDto>($"{LineSelect} {where} ORDER BY l.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", prm);
        return new PagedResult<CommissionLineDto>(rows.ToList(), page, size, total);
    }

    public async Task<PagedResult<CommissionStatementDto>> ListAsync(long? partnerId, string? status, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionView);
        page = Math.Max(1, page);
        var size = Math.Clamp(pageSize, 1, 200);
        var prm = new { partnerId, status = Input.OptionalOneOf(status, "status", Statuses), skip = (page - 1) * size, size };
        const string where = "WHERE s.IsDeleted = 0 AND (@partnerId IS NULL OR s.PartnerId = @partnerId) AND (@status IS NULL OR s.Status = @status)";
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM agy.CommissionStatement s {where};", prm);
        var rows = await QueryAsync<StatementRow>($"{StatementSelect} {where} ORDER BY s.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", prm);
        return new PagedResult<CommissionStatementDto>(rows.Select(x => Map(x, [])).ToList(), page, size, total);
    }

    public async Task<CommissionStatementDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionView);
        var s = await LoadAsync(id);
        var detail = await DetailAsync(s);
        return await WithUnitCodesAsync(detail, properties, projects, ct) with { Tax = await TaxAsync(s, ct) };
    }

    public async Task<CommissionStatementDto> GenerateAsync(StatementGenerateRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionStatementManage);
        var partnerId = Input.Required(r.PartnerId, "partnerId");
        var le = Input.Required(r.LegalEntityId, "legalEntityId");
        if (!me.LegalEntityIds.Contains(le)) throw ValidationException.For("legalEntityId", "Pháp nhân không thuộc phạm vi làm việc.");
        var from = Input.Required(r.PeriodFrom, "periodFrom");
        var to = Input.Required(r.PeriodTo, "periodTo");
        if (to < from) throw ValidationException.For("periodTo", "Đến ngày không trước từ ngày.");
        if (await FirstAsync<string>("SELECT Status FROM agy.AgencyPartner WHERE Id = @partnerId AND IsDeleted = 0;", new { partnerId }) is null)
            throw ValidationException.For("partnerId", "Đối tác không tồn tại.");
        var id = await Db.InTransactionAsync(async () =>
        {
            await ExecAsync("SELECT Id FROM agy.AgencyPartner WITH (UPDLOCK, HOLDLOCK) WHERE Id = @partnerId;", new { partnerId });
            var no = $"BKHH{await ScalarAsync<long>("SELECT NEXT VALUE FOR agy.CommissionStatementNo;"):000000}";
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO agy.CommissionStatement (TenantId, LegalEntityId, StatementNo, PartnerId, PeriodFrom, PeriodTo, Status, CreatedBy)
                    OUTPUT INSERTED.Id VALUES (@TenantId, @le, @no, @partnerId, @from, @to, 'DRAFT', @UserId);
                    """, new { me.TenantId, le, no, partnerId, from, to, me.UserId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException("Đại lý đã có bảng kê cho kỳ này (chưa hủy).", "AGY_COMMISSION_STATEMENT_EXISTS");
            }
            var n = await ExecAsync("""
                UPDATE agy.CommissionLine SET Status = 'IN_STATEMENT', StatementId = @newId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE PartnerId = @partnerId AND LegalEntityId = @le AND Status = 'EARNED' AND EarnedOn <= @to AND IsDeleted = 0;
                """, new { newId, me.UserId, partnerId, le, to });
            if (n == 0) throw new BusinessRuleException("AGY_COMMISSION_NOTHING_TO_STATE", "Không có dòng hoa hồng đã ghi nhận đến hết kỳ để lập bảng kê.");
            await TotalsAsync(newId);
            await audit.WriteAsync("CREATE", Entity, newId, after: new { no, partnerId, from, to, lines = n }, legalEntityId: le, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>A manual adjustment (positive or negative, whole đồng, reason required) on a DRAFT statement.</summary>
    public async Task<CommissionStatementDto> AdjustAsync(long id, StatementAdjustRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionStatementManage);
        var rv = Input.RowVersion(r.RowVersion);
        var amount = Input.Required(r.Amount, "amount");
        if (amount == 0 || amount != decimal.Round(amount) || Math.Abs(amount) > 1_000_000_000_000m)
            throw ValidationException.For("amount", "Số tiền điều chỉnh khác 0, là số đồng nguyên.");
        var reason = Input.Reason(r.Reason);
        var s = await LoadAsync(id);
        if (s.Status != "DRAFT") throw new BusinessRuleException("AGY_COMMISSION_STATEMENT_NOT_DRAFT", "Chỉ điều chỉnh bảng kê nháp.");
        (long? Tx, string? No, long? Project, long? Property) unit = default;
        if (r.TransactionId is { } tx)
        {
            unit = await FirstAsync<(long?, string?, long?, long?)>("""
                SELECT TOP (1) TransactionId, TransactionNo, ProjectId, PropertyId FROM agy.CommissionLine
                WHERE TransactionId = @tx AND PartnerId = @PartnerId AND IsDeleted = 0;
                """, new { tx, s.PartnerId });
            if (unit.Tx is null) throw ValidationException.For("transactionId", "Giao dịch không có dòng hoa hồng của đại lý này.");
        }
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("UPDATE agy.CommissionStatement SET UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;",
                    new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            var lineId = await ScalarAsync<long>("""
                INSERT INTO agy.CommissionLine (TenantId, LegalEntityId, PartnerId, TransactionId, TransactionNo, ProjectId, PropertyId, LineType, LineKey, Amount, Status,
                    EarnedOn, StatementId, EvidenceJson, Reason, CreatedBy)
                OUTPUT INSERTED.Id
                VALUES (@TenantId, @LegalEntityId, @PartnerId, @Tx, @No, @Project, @Property, 'MANUAL', @key, @amount, 'IN_STATEMENT', @PeriodTo, @id, @ev, @reason, @UserId);
                """, new { me.TenantId, s.LegalEntityId, s.PartnerId, unit.Tx, unit.No, unit.Project, unit.Property, key = $"M:{id}:{Guid.NewGuid():N}", amount,
                s.PeriodTo, id, ev = JsonSerializer.Serialize(new { manual = true, by = me.UserId, amountsExcludeVat = true }), reason, me.UserId });
            await TotalsAsync(id);
            await audit.WriteAsync("ADJUST", Entity, id, after: new { lineId, amount, reason, r.TransactionId }, legalEntityId: s.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Removes a manual adjustment from a DRAFT statement (the line is reversed, kept for audit).</summary>
    public async Task<CommissionStatementDto> RemoveAdjustmentAsync(long id, long lineId, StatementActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionStatementManage);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var s = await LoadAsync(id);
        if (s.Status != "DRAFT") throw new BusinessRuleException("AGY_COMMISSION_STATEMENT_NOT_DRAFT", "Chỉ sửa bảng kê nháp.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("UPDATE agy.CommissionStatement SET UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;",
                    new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            if (await ExecAsync("""
                    UPDATE agy.CommissionLine SET Status = 'REVERSED', ReversedAt = SYSUTCDATETIME(), ReverseReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @lineId AND StatementId = @id AND LineType = 'MANUAL' AND Status = 'IN_STATEMENT';
                    """, new { reason, me.UserId, lineId, id }) == 0)
                throw new NotFoundException("Điều chỉnh", lineId);
            await TotalsAsync(id);
            await audit.WriteAsync("REMOVE_ADJUSTMENT", Entity, id, after: new { lineId, reason }, legalEntityId: s.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<CommissionStatementDto> SubmitAsync(long id, StatementActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionStatementManage);
        var rv = Input.RowVersion(r.RowVersion);
        var s = await LoadAsync(id);
        if (s.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình bảng kê nháp.");
        var pit = await PitAsync(s, ct);   // payee profile required; PIT from approved parameters only (RULE_NOT_CONFIGURED otherwise)
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE agy.CommissionStatement SET Status = 'SUBMITTED', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(), AgencyResponse = NULL,
                        AgencyResponseNote = NULL, AgencyRespondedBy = NULL, AgencyRespondedAt = NULL, PayeeType = @PayeeType, PitBase = @Base,
                        PitRatePct = @RatePct, PitThreshold = @Threshold, PitWithheld = @Withheld, PitEstimated = @Withheld, PitExemptReason = @ExemptReason,
                        TaxEvidenceJson = @Evidence, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { me.UserId, pit.PayeeType, pit.Base, pit.RatePct, pit.Threshold, pit.Withheld, pit.ExemptReason, pit.Evidence, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            foreach (var rule in pit.Rules)
                await rules.RecordEvaluationAsync(rule, Entity, id, JsonSerializer.Serialize(new { s.TotalAmount, pit.PayeeType }),
                    JsonSerializer.Serialize(new { pit.Withheld, pit.ExemptReason }), ct);
            await workflow.SubmitAsync(new WorkflowSubmission(CommissionStatementWorkflowHandler.Type, id,
                $"Bảng kê hoa hồng {s.StatementNo} – {s.PartnerName} ({s.PeriodFrom:dd/MM/yyyy}–{s.PeriodTo:dd/MM/yyyy})", s.StatementNo, s.TotalAmount, s.LegalEntityId,
                ExcludedApproverIds: new[] { s.CreatedBy ?? me.UserId, me.UserId }.Distinct().ToList()), ct);
            await audit.WriteAsync("SUBMIT", Entity, id, before: new { s.Status }, after: new { Status = "SUBMITTED", s.TotalAmount }, legalEntityId: s.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Discards a DRAFT statement: its lines go back to EARNED (manual adjustments are reversed).</summary>
    public async Task<CommissionStatementDto> CancelAsync(long id, StatementActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AgencyPermissions.CommissionStatementManage);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var s = await LoadAsync(id);
        if (s.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ hủy bảng kê nháp.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE agy.CommissionStatement SET Status = 'CANCELLED', CancelReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { reason, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await ExecAsync("""
                UPDATE agy.CommissionLine SET Status = 'REVERSED', ReversedAt = SYSUTCDATETIME(), ReverseReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE StatementId = @id AND LineType = 'MANUAL' AND Status = 'IN_STATEMENT';
                UPDATE agy.CommissionLine SET Status = 'EARNED', StatementId = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE StatementId = @id AND Status = 'IN_STATEMENT';
                """, new { reason, me.UserId, id });
            await audit.WriteAsync("CANCEL", Entity, id, before: new { s.Status }, after: new { Status = "CANCELLED", reason }, legalEntityId: s.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Records the payment made outside the system (reference and date typed by a person); the lines become PAID. Nothing is transferred or posted.</summary>
    public async Task<CommissionStatementDto> MarkPaidAsync(long id, StatementPaidRequest r, CancellationToken ct = default)
    {
        // ADR-095 (BQ-173): only payment accounting records the payment, never the sales side – and not the statement's author / submitter / approver.
        permissions.Ensure(AgencyPermissions.CommissionStatementMarkPaid);
        var rv = Input.RowVersion(r.RowVersion);
        var reference = Input.Text(r.PaymentReference, "paymentReference", 100);
        var paidDate = Input.Required(r.PaidDate, "paidDate");
        if (paidDate > clock.BusinessToday) throw ValidationException.For("paidDate", "Ngày chi không sau hôm nay.");
        var method = Input.OneOf(r.PaymentMethod, "paymentMethod", PaymentMethods);
        var s = await LoadAsync(id);
        if (s.Status != "APPROVED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ ghi đã chi cho bảng kê đã duyệt.");
        if (me.UserId is { } uid && (uid == s.CreatedBy || uid == s.SubmittedBy || uid == s.ApprovedBy))
            throw new BusinessRuleException("SOD_VIOLATION", "Người lập / trình / duyệt bảng kê không được ghi đã chi (tách nhiệm vụ).");
        var tax = await TaxRowAsync(id);
        EnsurePayable(tax);
        // ADR-095 (BQ-177): PIT is final at the actual payment date (rate / threshold in force then); the figure at submission was an estimate.
        PitResult? pit = tax.PayeeType == "CA_NHAN" ? await PitAsync(s, ct, paidDate) : null;
        var splitWarning = pit is not null && await PitSplitWarningAsync(s, pit, paidDate);
        var pitWithheld = pit?.Withheld ?? tax.PitWithheld ?? 0;
        var net = s.TotalAmount + (tax.InvoiceVatAmount ?? 0) - pitWithheld;
        ResolvedRule? cashRule = null;
        var cashFlag = false;
        if (method == "CASH")
        {
            cashRule = await rules.RequireAsync(CommissionTaxRules.PaymentNonCashThreshold, new RuleScope(s.LegalEntityId), paidDate, ct);
            cashFlag = CommissionTax.Threshold(cashRule).Reached(Math.Abs(net));
        }
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE agy.CommissionStatement SET Status = 'PAID', PaymentReference = @reference, PaidDate = @paidDate, PaidRecordedBy = @UserId,
                        PaidRecordedAt = SYSUTCDATETIME(), PaymentMethod = @method, NetPaid = @net, CashOverThreshold = @cashFlag,
                        PitBase = CASE WHEN @hasPit = 1 THEN @PitBase ELSE PitBase END, PitRatePct = CASE WHEN @hasPit = 1 THEN @PitRatePct ELSE PitRatePct END,
                        PitThreshold = CASE WHEN @hasPit = 1 THEN @PitThreshold ELSE PitThreshold END,
                        PitWithheld = CASE WHEN @hasPit = 1 THEN @PitWithheld ELSE PitWithheld END,
                        PitExemptReason = CASE WHEN @hasPit = 1 THEN @PitExemptReason ELSE PitExemptReason END,
                        TaxEvidenceJson = CASE WHEN @hasPit = 1 THEN @PitEvidence ELSE TaxEvidenceJson END, PitSplitWarning = @splitWarning,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'APPROVED' AND RowVersion = @rv;
                    """, new { reference, paidDate, method, net, cashFlag, hasPit = pit is not null, PitBase = pit?.Base, PitRatePct = pit?.RatePct,
                    PitThreshold = pit?.Threshold, PitWithheld = pit?.Withheld, PitExemptReason = pit?.ExemptReason, PitEvidence = pit?.Evidence, splitWarning,
                    me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            if (pit is not null)
                foreach (var rule in pit.Rules)
                    await rules.RecordEvaluationAsync(rule, Entity, id, JsonSerializer.Serialize(new { s.TotalAmount, pit.PayeeType, paidDate }),
                        JsonSerializer.Serialize(new { pit.Withheld, pit.ExemptReason, splitWarning }), ct);
            await ExecAsync("""
                UPDATE agy.CommissionLine SET Status = 'PAID', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE StatementId = @id AND Status = 'IN_STATEMENT';
                """, new { me.UserId, id });
            if (cashRule is not null)
                await rules.RecordEvaluationAsync(cashRule, Entity, id, JsonSerializer.Serialize(new { method, net, paidDate }),
                    JsonSerializer.Serialize(new { cashOverThreshold = cashFlag }), ct);
            await audit.WriteAsync("MARK_PAID", Entity, id, before: new { s.Status }, after: new { Status = "PAID", reference, paidDate, s.TotalAmount, method, net,
                cashOverThreshold = cashFlag, pitWithheld, pitSplitWarning = splitWarning }, legalEntityId: s.LegalEntityId, ct: ct);
            await accounting.SyncStatementAsync(id, ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    // ------------------------------------------------------------------ shared reads

    internal async Task TotalsAsync(long id) => await ExecAsync("""
        UPDATE s SET TotalAmount = ISNULL(x.Total, 0), LineCount = ISNULL(x.Cnt, 0)
        FROM agy.CommissionStatement s
        OUTER APPLY (SELECT SUM(l.Amount) AS Total, COUNT(*) AS Cnt FROM agy.CommissionLine l WHERE l.StatementId = s.Id AND l.Status IN ('IN_STATEMENT', 'PAID')) x
        WHERE s.Id = @id;
        """, new { id });

    internal async Task<StatementRow> LoadAsync(long id) =>
        await FirstAsync<StatementRow>($"{StatementSelect} WHERE s.Id = @id AND s.IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Bảng kê hoa hồng", id);

    internal async Task<CommissionStatementDto> DetailAsync(StatementRow s)
    {
        var lines = (await QueryAsync<CommissionLineDto>($"{LineSelect} WHERE l.StatementId = @Id AND l.IsDeleted = 0 ORDER BY l.TransactionNo, l.Id;", new { s.Id })).ToList();
        return Map(s, lines);
    }

    internal static CommissionStatementDto Map(StatementRow s, List<CommissionLineDto> lines)
    {
        var live = lines.Where(l => l.Status is "IN_STATEMENT" or "PAID").ToList();
        var units = live.GroupBy(l => (l.PropertyId, l.TransactionId)).Select(g => new StatementUnitTotal(g.Key.PropertyId, g.Key.TransactionId,
            g.First().TransactionNo, g.Sum(x => x.Amount), g.Count(), g.Select(x => x.ProjectId).FirstOrDefault(x => x is not null)))
            .OrderBy(u => u.TransactionNo ?? "~").ToList();
        return new(s.Id, s.StatementNo, s.LegalEntityId, s.PartnerId, s.PartnerName, s.PeriodFrom, s.PeriodTo, s.TotalAmount, s.LineCount, s.Status, s.SubmittedBy,
            s.SubmittedAt, s.ApprovedBy, s.ApprovedAt, s.PaymentReference, s.PaidDate, s.AgencyResponse, s.AgencyResponseNote, s.AgencyRespondedAt, s.CancelReason,
            s.CreatedBy, s.CreatedAt, Convert.ToBase64String(s.RowVersion), lines, units);
    }

    /// <summary>Unit and project codes of the per-unit totals, through the M06 / M04 contracts (no cross-schema SQL; ADR-002).</summary>
    internal static async Task<CommissionStatementDto> WithUnitCodesAsync(CommissionStatementDto d, IPropertySalesDirectory properties, IProjectDirectory projects,
        CancellationToken ct)
    {
        if (d.Units.Count == 0) return d;
        var propertyCodes = await properties.CodesAsync(d.Units.Where(u => u.PropertyId is not null).Select(u => u.PropertyId!.Value).Distinct().ToArray(), ct);
        var projectCodes = new Dictionary<long, string>();
        foreach (var pid in d.Units.Where(u => u.ProjectId is not null).Select(u => u.ProjectId!.Value).Distinct())
            if (await projects.GetProjectAsync(pid, ct) is { } p) projectCodes[pid] = p.ProjectCode;
        return d with
        {
            Units = d.Units.Select(u => u with
            {
                PropertyCode = u.PropertyId is { } id ? propertyCodes.GetValueOrDefault(id) : null,
                ProjectCode = u.ProjectId is { } pj ? projectCodes.GetValueOrDefault(pj) : null,
            }).ToList(),
        };
    }

    internal const string LineSelect = """
        SELECT l.Id, l.LegalEntityId, l.PartnerId, p.PartnerName, l.PolicyId, cp.PolicyCode, cp.VersionNo AS PolicyVersionNo, l.TransactionId, l.TransactionNo,
               l.ProjectId, l.PropertyId, l.LineType, l.StageKey, l.PeriodKey, l.Amount, l.BaseAmount, l.Status, l.EarnedOn, l.StatementId, st.StatementNo, l.Reason,
               l.ReverseReason, l.EvidenceJson, l.CreatedAt
        FROM agy.CommissionLine l JOIN agy.AgencyPartner p ON p.Id = l.PartnerId
             LEFT JOIN agy.CommissionPolicy cp ON cp.Id = l.PolicyId LEFT JOIN agy.CommissionStatement st ON st.Id = l.StatementId
        """;

    internal const string StatementSelect = """
        SELECT s.Id, s.StatementNo, s.LegalEntityId, s.PartnerId, p.PartnerName, s.PeriodFrom, s.PeriodTo, s.TotalAmount, s.LineCount, s.Status, s.SubmittedBy,
               s.SubmittedAt, s.ApprovedBy, s.ApprovedAt, s.PaymentReference, s.PaidDate, s.AgencyResponse, s.AgencyResponseNote, s.AgencyRespondedAt, s.CancelReason,
               s.CreatedBy, s.CreatedAt, s.RowVersion
        FROM agy.CommissionStatement s JOIN agy.AgencyPartner p ON p.Id = s.PartnerId
        """;

    internal sealed record StatementRow(long Id, string StatementNo, long LegalEntityId, long PartnerId, string PartnerName, DateOnly PeriodFrom, DateOnly PeriodTo,
        decimal TotalAmount, int LineCount, string Status, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? PaymentReference,
        DateOnly? PaidDate, string? AgencyResponse, string? AgencyResponseNote, DateTime? AgencyRespondedAt, string? CancelReason, long? CreatedBy, DateTime CreatedAt,
        byte[] RowVersion);
}

/// <summary>Workflow AGENCY_COMMISSION_STATEMENT: approved → APPROVED (approver ≠ author ≠ submitter; not while the agency disputes it); otherwise → DRAFT.</summary>
public sealed class CommissionStatementWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock, CommissionAccounting accounting) : RepositoryBase(db),
    IWorkflowDocumentHandler
{
    public const string Type = "AGENCY_COMMISSION_STATEMENT";
    public static WorkflowDocumentType Registration => new(Type, "Duyệt bảng kê hoa hồng đại lý", AgencyModule.Code, AgencyPermissions.CommissionStatementApprove, []);
    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var s = await LockAsync(o.DocumentId);
        var self = WorkflowSelfApproval.Check(o, "Người lập / trình bảng kê không tự duyệt.", s.CreatedBy, s.SubmittedBy);   // ADR-129
        if (s.AgencyResponse == "DISPUTED")
            throw new BusinessRuleException("AGY_COMMISSION_STATEMENT_DISPUTED", "Đại lý đang khiếu nại bảng kê – trả lại để điều chỉnh trước khi duyệt.");
        await SetAsync(o, s, "APPROVED", "APPROVE", true, ct, self);
        await accounting.SyncStatementAsync(s.Id, ct);   // ADR-080: accounting events (nothing posted; none without an approved cost method)
    }

    public async Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LockAsync(o.DocumentId), "DRAFT", "REJECT", false, ct);
    public async Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LockAsync(o.DocumentId), "DRAFT", "RETURN", false, ct);
    public async Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LockAsync(o.DocumentId), "DRAFT", "WITHDRAW", false, ct);

    private async Task<(long Id, long LegalEntityId, string Status, long? CreatedBy, long? SubmittedBy, string? AgencyResponse)> LockAsync(long id)
    {
        var s = await FirstAsync<(long Id, long LegalEntityId, string Status, long? CreatedBy, long? SubmittedBy, string? AgencyResponse)>("""
            SELECT Id, LegalEntityId, Status, CreatedBy, SubmittedBy, AgencyResponse FROM agy.CommissionStatement WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;
            """, new { id });
        if (s == default) throw new NotFoundException("Bảng kê hoa hồng", id);
        if (s.Status != "SUBMITTED") throw new BusinessRuleException("INVALID_TRANSITION", "Bảng kê không ở trạng thái chờ duyệt.");
        return s;
    }

    private async Task SetAsync(WorkflowOutcome o, (long Id, long LegalEntityId, string Status, long? CreatedBy, long? SubmittedBy, string? AgencyResponse) s,
        string to, string action, bool approve, CancellationToken ct, bool self = false)
    {
        await ExecAsync("""
            UPDATE agy.CommissionStatement SET Status = @to, ApprovedBy = CASE WHEN @approve = 1 THEN @ActorUserId END, SelfApproved = CASE WHEN @approve = 1 AND @self = 1 THEN 1 ELSE 0 END,
                ApprovedAt = CASE WHEN @approve = 1 THEN @now END, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'SUBMITTED';
            """, new { to, approve, self, o.ActorUserId, now = clock.UtcNow, s.Id });
        await audit.WriteAsync(action, CommissionStatementService.Entity, s.Id, before: new { s.Status },
            after: new { Status = to, o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: s.LegalEntityId, ct: ct);
    }
}

/// <summary>Agency portal (ADR-044/076): the signed-in agency sees only its own commission lines and its statements once submitted; confirms or disputes.</summary>
public sealed class AgencyCommissionPortal(IDbSession db, ICurrentUser me, IAuditLog audit, IPropertySalesDirectory properties, IProjectDirectory projects)
    : RepositoryBase(db)
{
    public async Task<IReadOnlyList<CommissionLineDto>> LinesAsync(CancellationToken ct = default)
    {
        var partnerId = PortalAccess.Agency(me);
        return (await QueryAsync<CommissionLineDto>($"""
            {CommissionStatementService.LineSelect}
            WHERE l.PartnerId = @partnerId AND l.IsDeleted = 0 AND (l.StatementId IS NULL OR st.Status IN ('SUBMITTED', 'APPROVED', 'PAID'))
              AND l.LineType <> 'MANUAL'
            ORDER BY l.Id DESC OFFSET 0 ROWS FETCH NEXT 1000 ROWS ONLY;
            """, new { partnerId })).Select(l => l with { EvidenceJson = "{}" }).ToList();
    }

    public async Task<IReadOnlyList<CommissionStatementDto>> StatementsAsync(CancellationToken ct = default)
    {
        var partnerId = PortalAccess.Agency(me);
        return (await QueryAsync<CommissionStatementService.StatementRow>($"""
            {CommissionStatementService.StatementSelect} WHERE s.PartnerId = @partnerId AND s.IsDeleted = 0 AND s.Status IN ('SUBMITTED', 'APPROVED', 'PAID')
            ORDER BY s.Id DESC;
            """, new { partnerId })).Select(s => CommissionStatementService.Map(s, [])).ToList();
    }

    public async Task<CommissionStatementDto> StatementAsync(long id, CancellationToken ct = default)
    {
        var s = await OwnAsync(id);
        var lines = (await QueryAsync<CommissionLineDto>($"{CommissionStatementService.LineSelect} WHERE l.StatementId = @id AND l.IsDeleted = 0 ORDER BY l.TransactionNo, l.Id;",
            new { id })).Select(l => l with { EvidenceJson = "{}" }).ToList();
        return await CommissionStatementService.WithUnitCodesAsync(CommissionStatementService.Map(s, lines), properties, projects, ct);
    }

    public Task<CommissionStatementDto> ConfirmAsync(long id, AgencyResponseRequest r, CancellationToken ct = default) => RespondAsync(id, "CONFIRMED",
        Input.Optional(r.Note, "note", 1000), ct);

    public Task<CommissionStatementDto> DisputeAsync(long id, AgencyResponseRequest r, CancellationToken ct = default) => RespondAsync(id, "DISPUTED",
        Input.Reason(r.Note, "note"), ct);

    private async Task<CommissionStatementDto> RespondAsync(long id, string response, string? note, CancellationToken ct)
    {
        var s = await OwnAsync(id);
        if (s.Status is not ("SUBMITTED" or "APPROVED"))
            throw new BusinessRuleException("AGY_COMMISSION_STATEMENT_CLOSED", "Bảng kê đã chi trả – liên hệ chủ đầu tư nếu cần.");
        await Db.InTransactionAsync(async () =>
        {
            await ExecAsync("""
                UPDATE agy.CommissionStatement SET AgencyResponse = @response, AgencyResponseNote = @note, AgencyRespondedBy = @UserId, AgencyRespondedAt = SYSUTCDATETIME(),
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND Status IN ('SUBMITTED', 'APPROVED');
                """, new { response, note, me.UserId, id });
            await audit.WriteAsync($"AGENCY_{response}", CommissionStatementService.Entity, id, after: new { response, note }, legalEntityId: s.LegalEntityId, ct: ct);
        }, ct: ct);
        return await StatementAsync(id, ct);
    }

    private async Task<CommissionStatementService.StatementRow> OwnAsync(long id)
    {
        var partnerId = PortalAccess.Agency(me);
        return await FirstAsync<CommissionStatementService.StatementRow>($"""
            {CommissionStatementService.StatementSelect} WHERE s.Id = @id AND s.PartnerId = @partnerId AND s.IsDeleted = 0 AND s.Status IN ('SUBMITTED', 'APPROVED', 'PAID');
            """, new { id, partnerId }) ?? throw new NotFoundException("Bảng kê hoa hồng", id);
    }
}
