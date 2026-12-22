using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Contract.Contracts;
using LandBase.Modules.Legal.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Contract;

public sealed record PaymentMethodChangePreviewRequest(long? TransactionId, long? ToPlanId);
/// <param name="ConsentChannel">How the customer agreed to the new method (IN_PERSON, PORTAL, EMAIL, ZALO) – recorded as the acceptance channel of
/// the new quotation before signing.</param>
/// <param name="EvidenceDocumentId">Optional file of the customer's agreement.</param>
/// <param name="DocumentId">Optional file of the amendment (after signing) or of the new draft version (before signing).</param>
public sealed record PaymentMethodChangeCreateRequest(long? TransactionId, long? ToPlanId, string? Reason, string? ConsentChannel, long? EvidenceDocumentId,
    long? DocumentId);
public sealed record PaymentMethodChangeActionRequest(string? RowVersion, string? Reason);
/// <param name="SignedDate">The signing date written on the amendment (BQ-192): not in the future, not before the contract's signing date.</param>
public sealed record PaymentMethodChangeSignRequest(DateOnly? SignedDate, string? RowVersion);

/// <summary>One installment of the before / after comparison. AmountPaid = money already on it (paid or waived), kept as it is.</summary>
public sealed record PmcInstallment(short SeqNo, string Name, string Component, DateOnly? DueDate, string? DueTermText, decimal AmountDue, decimal AmountPaid,
    string? Status);
public sealed record PmcSide(long PlanId, string? PlanName, decimal TotalPrice, decimal NetPriceExVat, decimal VatAmount, decimal MaintenanceFee,
    decimal DiscountTotal, IReadOnlyList<PmcInstallment> Installments, PaymentMethodSummary? Method);
/// <summary>
/// The recomputation of a payment method change (ADR-090): what the customer pays under the current method and under the new one. Before signing
/// the new side is a new quotation (same calculator and policy evaluation, same price basis); after signing it is the contract schedule of the new
/// method on the signing date with the money already collected deducted (only the unpaid remainder is re-scheduled; a due date already passed
/// moves to the effective date).
/// </summary>
public sealed record PaymentMethodChangePreview(string Phase, long TransactionId, string TransactionNo, long? ContractId, string? ContractNo,
    string? ContractStatus, PmcSide From, PmcSide To, decimal PaidAmount, DateOnly EffectiveDate, bool RequiresDiscountApproval, string? ApproverRole,
    string ApprovalVariant, IReadOnlyList<SalesRequotePolicy> Policies, IReadOnlyList<string> Warnings, string Fingerprint, PmcReprice Reprice)
{
    /// <summary>ADR-094 (BQ-187): the legal collection ceilings checked on the new price (passed – a breach is refused with PMC_LEGAL_CAP_EXCEEDED).</summary>
    public PmcCapCheck? LegalCaps { get; init; }
    /// <summary>ADR-094 (BQ-200): new installments already due on the effective (signing) date – overdue at once; the grace period still applies.</summary>
    public IReadOnlyList<PmcOverdueInstallment>? OverdueAtOnce { get; init; }
}

/// <summary>ADR-094: what recording the signing on a date would apply (nothing written).</summary>
/// <param name="Rescheduled">Money was collected after the approval: the remainder is split again on signing (BQ-201), the price is unchanged.</param>
public sealed record PaymentMethodChangeSignPreview(long Id, DateOnly SignedDate, bool Rescheduled, IReadOnlyList<PmcOverdueInstallment> OverdueAtOnce,
    IReadOnlyList<string> Warnings, PaymentMethodChangePreview Preview);

/// <summary>A new installment of an amendment already overdue when the amendment is recorded (ADR-094, BQ-200).</summary>
public sealed record PmcOverdueInstallment(short SeqNo, string Name, DateOnly DueDate, decimal AmountDue, int DaysOverdue, short GraceDays);

/// <summary>How the new price was computed (the <see cref="IPaymentMethodRepricer"/> seam): implementation, configured formula and version (null
/// for the default quotation calculator), price lines before / after and an explanation; with a formula (ADR-092) its step trace.</summary>
public sealed record PmcReprice(string RepricerCode, string? FormulaCode, int? FormulaVersionNo, string Explanation, IReadOnlyList<RepricePriceLine> PriceLines,
    IReadOnlyList<FormulaTraceStep>? FormulaTrace = null);

public sealed record PaymentMethodChangeDto(long Id, string ChangeNo, long LegalEntityId, long TransactionId, long ProjectId, long? ContractId, string Phase,
    long FromQuotationId, long FromPlanId, long ToPlanId, decimal FromTotalPrice, decimal ToTotalPrice, decimal PaidAmount, string Reason,
    string ConsentChannel, long? EvidenceDocumentId, long? DocumentId, string ApprovalVariant, string Status, long SubmittedBy, DateTime SubmittedAt,
    long? ApprovedBy, DateTime? ApprovedAt, DateOnly? EffectiveDate, long? NewQuotationId, long? NewScheduleId, int? ContractVersionNo,
    string? CloseReason, long? CreatedBy, DateTime CreatedAt, string RowVersion, JsonElement Preview, string RepricerCode, string? FormulaCode,
    int? FormulaVersionNo, long? FormulaSnapshotId = null)
{
    /// <summary>ADR-094: warnings of the action just done (signing: installments overdue at once, schedule split again – reprint).</summary>
    public IReadOnlyList<string>? Warnings { get; init; }
    /// <summary>ADR-092 (BQ-192): signing date of the amendment, who recorded it and when.</summary>
    public DateOnly? SignedDate { get; init; }
    public long? SignedBy { get; init; }
    public DateTime? SignedAt { get; init; }
    /// <summary>ADR-094 (BQ-201): the result applied at signing when the schedule was split again (money collected after the approval).</summary>
    public JsonElement? SignedPreview { get; init; }
}

/// <summary>
/// Payment method change after the quotation was accepted or the deposit paid (ADR-090, BQ-182): recomputed, compared before / after, approved
/// through workflow PAYMENT_METHOD_CHANGE by someone other than the requester, the creator and the deal's sales person (AI never approves:
/// the approve permission is HumanOnly). The request is created already submitted; it can be withdrawn while pending.
/// </summary>
public sealed class PaymentMethodChangeService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access,
    ISalesContracting sales, ISalesPaymentMethodChange requotes, IPaymentMethodRepricer repricer, IContractScheduling scheduling, ICollectionQuery collection, IPaymentSchedules schedules,
    IPaymentMethodDirectory methods, ContractService contracts, ContractChecker checker, TemplateService templates, IWorkflowEngine workflow,
    IAuditLog audit, IClock clock, ILegalEntityDirectory legalEntities, IBusinessRules rules, ILegalHoldQuery legalHolds) : RepositoryBase(db)
{
    public const string Entity = "ctr.PaymentMethodChange";
    public const string BeforeSigning = "BEFORE_SIGNING";
    public const string AfterSigning = "AFTER_SIGNING";
    /// <summary>The default repricer (M09 quotation calculator, no configured formula).</summary>
    public const string DefaultRepricerCode = "SALES_QUOTATION_DEFAULT";
    public static readonly string[] ConsentChannels = ["IN_PERSON", "PORTAL", "EMAIL", "ZALO"];

    public async Task<PaymentMethodChangePreview> PreviewAsync(PaymentMethodChangePreviewRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.PaymentMethodChangeRequest);
        var txId = Input.Required(r.TransactionId, "transactionId");
        var toPlanId = Input.Required(r.ToPlanId, "toPlanId");
        await DealAsync(txId, ContractPermissions.PaymentMethodChangeRequest, ct);
        return (await ComputeAsync(txId, toPlanId, ct)).Preview;
    }

    public async Task<PaymentMethodChangeDto> CreateAsync(PaymentMethodChangeCreateRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.PaymentMethodChangeRequest);
        var txId = Input.Required(r.TransactionId, "transactionId");
        var toPlanId = Input.Required(r.ToPlanId, "toPlanId");
        var reason = Input.Reason(r.Reason);
        var consent = Input.OneOf(r.ConsentChannel, "consentChannel", ConsentChannels);
        var deal = await DealAsync(txId, ContractPermissions.PaymentMethodChangeRequest, ct);
        await EnsureNoUnsignedAmendmentAsync(txId);
        var computed = await ComputeAsync(txId, toPlanId, ct);
        var p = computed.Preview;
        if (r.EvidenceDocumentId is { } ev) await templates.RequireDocumentAsync(ev, deal.LegalEntityId, "evidenceDocumentId", ct);
        if (r.DocumentId is { } dd) await templates.RequireDocumentAsync(dd, deal.LegalEntityId, "documentId", ct);
        var now = clock.UtcNow;
        try
        {
            var id = await Db.InTransactionAsync(async () =>
            {
                await EnsureNoUnsignedAmendmentAsync(txId);
                var no = $"DPT{await ScalarAsync<long>("SELECT NEXT VALUE FOR ctr.PaymentMethodChangeNo;"):00000000}";
                var newId = await ScalarAsync<long>("""
                    INSERT INTO ctr.PaymentMethodChange (TenantId, LegalEntityId, ChangeNo, TransactionId, ProjectId, ContractId, Phase, FromQuotationId,
                        FromPlanId, ToPlanId, FromTotalPrice, ToTotalPrice, PaidAmount, Reason, PreviewJson, Fingerprint, ApprovalVariant, ConsentChannel,
                        EvidenceDocumentId, Status, SubmittedBy, SubmittedAt, DocumentId, RepricerCode, FormulaCode, FormulaVersionNo, RepriceJson, CreatedBy)
                    OUTPUT INSERTED.Id
                    VALUES (@TenantId, @LegalEntityId, @no, @TransactionId, @ProjectId, @ContractId, @Phase, @FromQuotationId, @FromPlanId, @ToPlanId,
                        @FromTotalPrice, @ToTotalPrice, @PaidAmount, @reason, @json, @Fingerprint, @ApprovalVariant, @consent, @EvidenceDocumentId,
                        'PENDING_APPROVAL', @UserId, @now, @DocumentId, @RepricerCode, @FormulaCode, @FormulaVersionNo, @repriceJson, @UserId);
                    """, new
                {
                    me.TenantId, deal.LegalEntityId, no, TransactionId = txId, deal.ProjectId, p.ContractId, p.Phase, computed.FromQuotationId,
                    FromPlanId = p.From.PlanId, ToPlanId = toPlanId, FromTotalPrice = p.From.TotalPrice, ToTotalPrice = p.To.TotalPrice, p.PaidAmount, reason,
                    json = JsonSerializer.Serialize(p, JsonOptions), p.Fingerprint, p.ApprovalVariant, consent, r.EvidenceDocumentId, me.UserId, now,
                    r.DocumentId, computed.Reprice.RepricerCode, computed.Reprice.FormulaCode, computed.Reprice.FormulaVersionNo,
                    repriceJson = JsonSerializer.Serialize(computed.Reprice, JsonOptions),
                });
                if (computed.Reprice.FormulaCode is not null) await StoreFormulaSnapshotAsync(newId, deal.PropertyId, txId, toPlanId, computed, ct);
                var excluded = new List<long> { me.UserId, deal.SalesUserId };
                await workflow.SubmitAsync(new WorkflowSubmission(PaymentMethodChangeWorkflowHandler.Type, newId,
                    $"Đổi phương thức thanh toán {deal.TransactionNo}: {p.From.PlanName} → {p.To.PlanName}", no, p.To.TotalPrice, deal.LegalEntityId,
                    p.ApprovalVariant, excluded.Distinct().ToList()), ct);
                await audit.WriteAsync("SUBMIT", Entity, newId, after: new { no, txId, p.Phase, p.ContractId, fromPlanId = p.From.PlanId, toPlanId,
                    fromTotal = p.From.TotalPrice, toTotal = p.To.TotalPrice, p.PaidAmount, p.ApprovalVariant, consent, reason }, legalEntityId: deal.LegalEntityId, ct: ct);
                return newId;
            }, ct: ct);
            return await GetAsync(id, ct);
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new ConflictException("Giao dịch đã có một đề nghị đổi phương thức thanh toán đang chờ duyệt.", "PMC_PENDING_EXISTS");
        }
    }

    /// <summary>
    /// The requester (or anyone holding the request permission on the project) withdraws a pending request – or, ADR-092, an approved amendment
    /// after signing that the customer did not sign (nothing was applied: the old schedule and price stay).
    /// </summary>
    public async Task<PaymentMethodChangeDto> WithdrawAsync(long id, PaymentMethodChangeActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.PaymentMethodChangeRequest);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var x = await LoadAsync(id, ContractPermissions.PaymentMethodChangeRequest, ct);
        if (x is { Status: "APPROVED", Phase: AfterSigning, SignedDate: null })
        {
            await Db.InTransactionAsync(async () =>
            {
                if (await ExecAsync("""
                        UPDATE ctr.PaymentMethodChange SET Status = 'WITHDRAWN', CloseReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND Status = 'APPROVED' AND Phase = 'AFTER_SIGNING' AND SignedDate IS NULL AND RowVersion = @rv;
                        """, new { id, reason, me.UserId, rv }) == 0)
                    throw new ConcurrencyConflictException();
                await audit.WriteAsync("WITHDRAW_UNSIGNED", Entity, id, before: new { x.Status }, after: new { Status = "WITHDRAWN", reason },
                    legalEntityId: x.LegalEntityId, ct: ct);
            }, ct: ct);
            return await GetAsync(id, ct);
        }
        if (x.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ rút đề nghị đang chờ duyệt hoặc phụ lục đã duyệt chưa ký.");
        await Db.InTransactionAsync(async () =>
        {
            await workflow.WithdrawAsync(PaymentMethodChangeWorkflowHandler.Type, id, reason, ct);
            if (await ExecAsync("""
                    UPDATE ctr.PaymentMethodChange SET Status = 'WITHDRAWN', CloseReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'PENDING_APPROVAL' AND RowVersion = @rv;
                    """, new { id, reason, me.UserId, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("WITHDRAW", Entity, id, before: new { x.Status }, after: new { Status = "WITHDRAWN", reason }, legalEntityId: x.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>
    /// ADR-092 (owner's decision BQ-192): records the signing of an approved amendment after signing. The amendment takes effect on the signing
    /// date written on it (not in the future, not before the contract was signed, ADR-094 / BQ-200: at most maxBackdateDays of
    /// CTR_PAYMENT_METHOD_CHANGE_SETTINGS in the past – PMC_SIGNED_DATE_TOO_OLD): the new schedule (with the new method's penalty policy), the
    /// recalculated contract price and the new contract version apply from that date; until then the old schedule stays in force. The result is
    /// recomputed with the price of the approved request (same pricing date). ADR-094 (BQ-201): when only the money collected changed since
    /// the approval (same new price, same method and formula version) the remaining schedule is split again on the signing date without a new
    /// approval – the approved result stays in PreviewJson, the applied one is kept in SignedPreviewJson and audited RESCHEDULED_ON_SIGN; a
    /// different price is PMC_STALE (the amendment is withdrawn and a new request made). The response warns about installments overdue at once
    /// (BQ-200, grace still applies) and about a reprint when the schedule was split again. No accounting entry.
    /// </summary>
    public async Task<PaymentMethodChangeDto> SignAsync(long id, PaymentMethodChangeSignRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.ContractSignRecord);
        var rv = Input.RowVersion(r.RowVersion);
        var signedDate = r.SignedDate ?? throw ValidationException.For("signedDate", "Nhập ngày ký phụ lục.");
        var x0 = await LoadAsync(id, ContractPermissions.ContractSignRecord, ct);
        // ADR-122 (LD-014): no appendix (phụ lục) is signed for a unit or transaction under an active legal hold.
        if (await sales.GetDealAsync(x0.TransactionId, ct) is { } heldDeal)
            await legalHolds.EnsureNotHeldAsync(heldDeal.PropertyId, heldDeal.TransactionId, "ký phụ lục đổi phương thức thanh toán", ct);
        await CheckSignDateAsync(x0, signedDate, ct);
        IReadOnlyList<string> warnings = [];
        await Db.InTransactionAsync(async () =>
        {
            var x = await LockAsync(id, "APPROVED");
            if (!x.RowVersion.AsSpan().SequenceEqual(rv)) throw new ConcurrencyConflictException();
            var (computed, rescheduled) = await ComputeForSignAsync(x, signedDate, ct);
            warnings = SignWarnings(computed.Preview, rescheduled);
            var cc = computed.Contract!;
            var a = computed.Amendment!;
            await checker.RequireDepositOffsetAsync(cc.LegalEntityId, cc.ProjectId, signedDate, ct);
            var newScheduleId = await schedules.AmendContractScheduleAsync(new ContractScheduleAmendment(cc.TransactionId, cc.Id, cc.ContractNo, x.ChangeNo,
                cc.LegalEntityId, cc.ProjectId, signedDate, a.Lines, x.ToPlanId, a.Schedule.PaymentMethodName, a.Schedule.PenaltyPolicyId), ct);
            // ADR-092: the recalculated price becomes the contract price (guarded procedure; no accounting entry).
            if (a.Price is { } price) await contracts.ApplyAmendmentPriceAsync(cc, x.Id, x.ChangeNo, price, ct);
            var versionNo = await contracts.InsertAmendmentVersionAsync(cc, x.Id, x.ChangeNo, x.DocumentId, x.ToPlanId, a.Schedule, a.Items,
                computed.Preview.PaidAmount, ct, a.Price);
            var signedPreview = rescheduled ? JsonSerializer.Serialize(computed.Preview, JsonOptions) : null;
            if (await ExecAsync("""
                    UPDATE ctr.PaymentMethodChange SET Status = 'SIGNED', SignedDate = @signedDate, SignedBy = @UserId, SignedAt = SYSUTCDATETIME(),
                        EffectiveDate = @signedDate, NewScheduleId = @newScheduleId, ContractVersionNo = @versionNo, SignedPreviewJson = @signedPreview,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @Id AND Status = 'APPROVED' AND SignedDate IS NULL;
                    """, new { signedDate, me.UserId, newScheduleId, versionNo, signedPreview, x.Id }) == 0)
                throw new ConcurrencyConflictException();
            if (rescheduled)
            {
                var approved = JsonSerializer.Deserialize<PaymentMethodChangePreview>(x.PreviewJson, JsonOptions);
                await audit.WriteAsync("RESCHEDULED_ON_SIGN", Entity, x.Id,
                    before: new { paidAmount = approved?.PaidAmount, installments = approved?.To.Installments },
                    after: new { paidAmount = computed.Preview.PaidAmount, installments = computed.Preview.To.Installments, signedDate },
                    legalEntityId: x.LegalEntityId, ct: ct);
            }
            await audit.WriteAsync("SIGN", Entity, x.Id, before: new { x.Status }, after: new { Status = "SIGNED", signedDate, effectiveDate = signedDate,
                newScheduleId, versionNo, newPrice = a.Price, rescheduled, overdueAtOnce = computed.Preview.OverdueAtOnce }, legalEntityId: x.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct) with { Warnings = warnings };
    }

    /// <summary>
    /// ADR-094 (BQ-200 / BQ-201): what recording the signing on that date would apply – the recomputed amendment, whether the schedule is split
    /// again because money arrived after the approval, the installments overdue at once and the warnings. Nothing is written.
    /// </summary>
    public async Task<PaymentMethodChangeSignPreview> SignPreviewAsync(long id, PaymentMethodChangeSignRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.ContractSignRecord);
        var signedDate = r.SignedDate ?? throw ValidationException.For("signedDate", "Nhập ngày ký phụ lục.");
        var x = await LoadAsync(id, ContractPermissions.ContractSignRecord, ct);
        await CheckSignDateAsync(x, signedDate, ct);
        var (computed, rescheduled) = await ComputeForSignAsync(x, signedDate, ct);
        return new PaymentMethodChangeSignPreview(id, signedDate, rescheduled, computed.Preview.OverdueAtOnce ?? [], SignWarnings(computed.Preview, rescheduled),
            computed.Preview);
    }

    private async Task CheckSignDateAsync(Row x, DateOnly signedDate, CancellationToken ct)
    {
        if (x.Phase != AfterSigning || x.Status != "APPROVED" || x.SignedDate is not null)
            throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ ghi nhận ký cho phụ lục đổi phương thức sau ký đã được duyệt và chưa ký.");
        var today = clock.BusinessToday;
        if (signedDate > today)
            throw new BusinessRuleException("PMC_SIGNED_DATE_IN_FUTURE", "Ngày ký phụ lục không được sau ngày hôm nay.");
        var maxDays = await MaxBackdateDaysAsync(x.LegalEntityId, x.ProjectId, ct);
        if (signedDate < today.AddDays(-maxDays))
            throw new BusinessRuleException("PMC_SIGNED_DATE_TOO_OLD",
                $"Ngày ký phụ lục lùi quá {maxDays} ngày so với hôm nay (CTR_PAYMENT_METHOD_CHANGE_SETTINGS.maxBackdateDays).",
                new Dictionary<string, string[]> { ["signedDate"] = [signedDate.ToString("yyyy-MM-dd")], ["maxBackdateDays"] = [maxDays.ToString()] });
        var c = await contracts.ActiveContractAsync(x.TransactionId);
        if (c is not { Status: "SIGNED" } || c.Id != x.ContractId)
            throw new BusinessRuleException("PMC_CONTRACT_NOT_SIGNED", "Không tìm thấy hợp đồng đã ký có hiệu lực của phụ lục.");
        if (c.SignedDate is { } cs && signedDate < cs)
            throw new BusinessRuleException("PMC_SIGNED_BEFORE_CONTRACT", $"Ngày ký phụ lục không được trước ngày ký hợp đồng ({cs:dd/MM/yyyy}).");
    }

    /// <summary>Default of maxBackdateDays when the business has not configured CTR_PAYMENT_METHOD_CHANGE_SETTINGS (expert's recommendation, BQ-200).</summary>
    public const int DefaultMaxBackdateDays = 30;

    private async Task<int> MaxBackdateDaysAsync(long legalEntityId, long projectId, CancellationToken ct)
    {
        var rule = await rules.ResolveAsync(ContractRules.PaymentMethodChangeSettings, new RuleScope(legalEntityId, projectId), clock.BusinessToday, ct);
        if (rule is null) return DefaultMaxBackdateDays;
        using var d = JsonDocument.Parse(rule.ValueJson);
        return d.RootElement.TryGetProperty("maxBackdateDays", out var v) && v.TryGetInt32(out var n) && n >= 0 ? n : DefaultMaxBackdateDays;
    }

    /// <summary>The amendment recomputed on the signing date with the approved pricing date. Same result ⇒ as approved; only the money collected
    /// (and so the split of the remainder) changed ⇒ rescheduled (BQ-201); the price changed ⇒ PMC_STALE.</summary>
    private async Task<(Computed Computed, bool Rescheduled)> ComputeForSignAsync(Row x, DateOnly signedDate, CancellationToken ct)
    {
        var computed = await ComputeAsync(x.TransactionId, x.ToPlanId, ct, PricingDate(x), signedDate);
        if (computed.Preview.Phase != AfterSigning || computed.Preview.ContractId != x.ContractId)
            throw new ConflictException("Hợp đồng đã thay đổi sau khi duyệt: hủy phụ lục này rồi lập đề nghị mới.", "PMC_STALE");
        if (computed.Preview.Fingerprint == x.Fingerprint) return (computed, false);
        var approved = JsonSerializer.Deserialize<PaymentMethodChangePreview>(x.PreviewJson, JsonOptions);
        var to = computed.Preview.To;
        var samePrice = approved is not null && approved.To.TotalPrice == to.TotalPrice && approved.To.NetPriceExVat == to.NetPriceExVat
                        && approved.To.VatAmount == to.VatAmount && approved.To.MaintenanceFee == to.MaintenanceFee && to.TotalPrice == x.ToTotalPrice
                        && computed.Reprice.RepricerCode == x.RepricerCode && computed.Reprice.FormulaCode == x.FormulaCode
                        && computed.Reprice.FormulaVersionNo == x.FormulaVersionNo;
        if (!samePrice)
            throw new ConflictException("Giá mới tính lại khác phụ lục đã duyệt (giá, công thức hoặc dữ liệu đầu vào đã thay đổi): hủy phụ lục này rồi lập đề nghị mới.",
                "PMC_STALE");
        return (computed, true);
    }

    private static IReadOnlyList<string> SignWarnings(PaymentMethodChangePreview p, bool rescheduled)
    {
        var w = new List<string>();
        if (rescheduled)
            w.Add($"Khách đã thanh toán thêm sau khi duyệt (đã thu {p.PaidAmount:#,##0}): phần còn lại được chia lại theo phương thức mới tại ngày ký, giá không đổi. "
                  + "Nếu bản phụ lục đã in có bảng đợt bằng số tiền thì cần in lại phụ lục.");
        foreach (var o in p.OverdueAtOnce ?? [])
            w.Add($"Đợt {o.SeqNo} ({o.Name}): {o.AmountDue:#,##0} đến hạn {o.DueDate:dd/MM/yyyy}, quá hạn ngay {o.DaysOverdue} ngày khi ghi nhận"
                  + (o.GraceDays > 0 ? $" (vẫn áp ân hạn {o.GraceDays} ngày)." : " (ân hạn theo chính sách phạt vẫn áp dụng)."));
        return w;
    }

    /// <summary>One change at a time: an approved amendment awaiting signature blocks a new request on the transaction.</summary>
    private async Task EnsureNoUnsignedAmendmentAsync(long txId)
    {
        if (await ScalarAsync<int>("""
                SELECT COUNT(*) FROM ctr.PaymentMethodChange
                WHERE TransactionId = @txId AND Phase = 'AFTER_SIGNING' AND Status = 'APPROVED' AND SignedDate IS NULL AND IsDeleted = 0;
                """, new { txId }) > 0)
            throw new ConflictException("Giao dịch có phụ lục đổi phương thức đã duyệt đang chờ ký: ghi nhận ký hoặc hủy phụ lục đó trước.", "PMC_AWAITING_SIGNATURE");
    }

    /// <summary>The pricing date of a request = the date it was computed and submitted (stored in its preview).</summary>
    private static DateOnly PricingDate(Row x)
    {
        using var d = JsonDocument.Parse(x.PreviewJson);
        return d.RootElement.TryGetProperty("effectiveDate", out var e) && e.ValueKind == JsonValueKind.String && DateOnly.TryParse(e.GetString(), out var v)
            ? v : DateOnly.FromDateTime(x.SubmittedAt);
    }

    public async Task<PaymentMethodChangeDto> GetAsync(long id, CancellationToken ct = default)
    {
        var permission = ViewPermission();
        return (await LoadAsync(id, permission, ct)).ToDto();
    }

    public async Task<IReadOnlyList<PaymentMethodChangeDto>> ListAsync(long? transactionId, CancellationToken ct = default)
    {
        var permission = ViewPermission();
        var txId = Input.Required(transactionId, "transactionId");
        await DealAsync(txId, permission, ct);
        return (await QueryAsync<Row>($"{Select} WHERE TransactionId = @txId AND IsDeleted = 0 ORDER BY Id DESC;", new { txId })).Select(x => x.ToDto()).ToList();
    }

    private string ViewPermission()
    {
        foreach (var p in new[] { ContractPermissions.PaymentMethodChangeRequest, ContractPermissions.PaymentMethodChangeApprove, ContractPermissions.ContractView })
            if (permissions.Has(p)) return p;
        permissions.Ensure(ContractPermissions.PaymentMethodChangeRequest);
        return ContractPermissions.PaymentMethodChangeRequest;
    }

    /// <summary>
    /// ADR-092: the request priced by the new method's formula keeps the snapshot of that evaluation (core.FormulaEvaluation, source
    /// ctr.PaymentMethodChange): the repricer runs again for this document inside the transaction; a different result is stale.
    /// </summary>
    private async Task StoreFormulaSnapshotAsync(long changeId, long propertyId, long txId, long toPlanId, Computed computed, CancellationToken ct)
    {
        var r = computed.Reprice;
        var again = await repricer.RepriceAsync(new RepriceInput(txId, propertyId, computed.FromQuotationId, toPlanId, (await methods.GetAsync(toPlanId, ct))?.VersionNo,
            clock.BusinessToday, Entity, changeId), ct);
        if (RepriceKey(again) != RepriceKey(r) || again.Requote.Fingerprint != r.Requote.Fingerprint || again.FormulaSnapshotId is not { } snapshotId)
            throw new ConflictException("Giá theo công thức vừa thay đổi trong lúc lưu đề nghị: tính thử lại rồi trình lại.", "PMC_STALE");
        await ExecAsync("UPDATE ctr.PaymentMethodChange SET FormulaSnapshotId = @snapshotId WHERE Id = @changeId AND Status = 'PENDING_APPROVAL' AND FormulaSnapshotId IS NULL;",
            new { snapshotId, changeId });
    }

    // ------------------------------------------------------------------------------------------------------------------ approval side

    /// <summary>Approval (workflow handler, in the engine's transaction): recomputes, refuses a different result, applies by phase.</summary>
    internal async Task ApproveAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var x = await LockAsync(o.DocumentId);
        var deal = await sales.GetDealAsync(x.TransactionId, ct) ?? throw new NotFoundException("Giao dịch", x.TransactionId);
        // ADR-129: the seller of the deal is its subject; allowed only when the workflow allows self-approval.
        var self = WorkflowSelfApproval.Check(o, "Người đề nghị / người bán của giao dịch không tự duyệt đổi phương thức thanh toán.", x.CreatedBy,
            x.SubmittedBy, deal.SalesUserId);
        // After signing the price of the request is the one computed when it was submitted (its pricing date); before signing as ADR-090.
        var computed = await ComputeAsync(x.TransactionId, x.ToPlanId, ct, x.Phase == AfterSigning ? PricingDate(x) : null);
        var p = computed.Preview;
        if (p.Phase != x.Phase || computed.FromQuotationId != x.FromQuotationId || p.Fingerprint != x.Fingerprint)
            throw new ConflictException("Giao dịch, hợp đồng, giá hoặc tiền đã thu đã thay đổi sau khi trình: kết quả tính lại khác – từ chối rồi lập đề nghị mới.",
                "PMC_STALE");
        var now = clock.UtcNow;
        DateOnly? effective = clock.BusinessToday;
        long? newQuotationId = null, newScheduleId = null;
        int? versionNo = null;
        if (x.Phase == BeforeSigning)
        {
            // The replacement quotation is computed by the same calculator – with the new method's price formula when it has one (ADR-092) – and
            // keeps its own snapshot of the formula evaluation.
            newQuotationId = await requotes.ReplaceAcceptedQuotationAsync(x.TransactionId, x.FromQuotationId, x.ToPlanId, computed.QuoteFingerprint!, x.ChangeNo,
                x.SubmittedBy, o.ActorUserId, x.ConsentChannel, x.EvidenceDocumentId, ct, selfApproved: self);
            if (await contracts.ActiveContractAsync(x.TransactionId) is { } c)
                versionNo = await contracts.ApplyPaymentMethodChangeAsync(c.Id, x.ChangeNo, x.DocumentId, ct);
        }
        else
        {
            // ADR-092 (BQ-192): approved = the amendment may be printed and signed; nothing applies until the signing is recorded (SignAsync) –
            // the old schedule stays in force and the effective date is the signing date.
            await checker.RequireDepositOffsetAsync(computed.Contract!.LegalEntityId, computed.Contract.ProjectId, clock.BusinessToday, ct);
            effective = null;
        }
        if (await ExecAsync("""
                UPDATE ctr.PaymentMethodChange SET Status = 'APPROVED', ApprovedBy = @ActorUserId, SelfApproved = @self, ApprovedAt = @now, EffectiveDate = @effective,
                    NewQuotationId = @newQuotationId, NewScheduleId = @newScheduleId, ContractVersionNo = @versionNo, UpdatedAt = SYSUTCDATETIME(),
                    UpdatedBy = @ActorUserId
                WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
                """, new { o.ActorUserId, self, now, effective, newQuotationId, newScheduleId, versionNo, x.Id }) == 0)
            throw new ConcurrencyConflictException();
        await audit.WriteAsync("APPROVE", Entity, x.Id, before: new { x.Status },
            after: new { Status = "APPROVED", effective, newQuotationId, newScheduleId, versionNo, awaitingSignature = x.Phase == AfterSigning, o.Comment,
                WorkflowInstanceId = o.InstanceId },
            legalEntityId: x.LegalEntityId, ct: ct);
    }

    internal async Task CloseAsync(WorkflowOutcome o, string action, string status, CancellationToken ct)
    {
        var x = await LockAsync(o.DocumentId);
        var reason = string.IsNullOrWhiteSpace(o.Comment) ? (status == "REJECTED" ? "Bị từ chối khi duyệt" : "Người trình rút đề nghị") : o.Comment.Trim();
        if (reason.Length > 1000) reason = reason[..1000];
        await ExecAsync("""
            UPDATE ctr.PaymentMethodChange SET Status = @status, CloseReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { status, reason, o.ActorUserId, x.Id });
        await audit.WriteAsync(action, Entity, x.Id, before: new { x.Status }, after: new { Status = status, reason, WorkflowInstanceId = o.InstanceId },
            legalEntityId: x.LegalEntityId, ct: ct);
    }

    private async Task<Row> LockAsync(long id, string status = "PENDING_APPROVAL")
    {
        var x = await FirstAsync<Row>($"{Select} WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;", new { id })
                ?? throw new NotFoundException("Đề nghị đổi phương thức thanh toán", id);
        if (x.Status != status)
            throw new BusinessRuleException("INVALID_TRANSITION", status == "PENDING_APPROVAL" ? "Đề nghị không ở trạng thái chờ duyệt." : "Đề nghị không ở trạng thái đã duyệt.");
        return x;
    }

    // ------------------------------------------------------------------------------------------------------------------ computation

    /// <param name="Price">The recalculated contract price when the new method changes it (ADR-092), null = the price stays.</param>
    private sealed record Amendment(ContractSchedule Schedule, IReadOnlyList<ContractScheduleLine> Lines, IReadOnlyList<ContractInstallment> Items,
        ContractService.AmendedPrice? Price);

    private sealed record Computed(PaymentMethodChangePreview Preview, long FromQuotationId, string? QuoteFingerprint, ContractService.Row? Contract,
        Amendment? Amendment, RepriceResult Reprice);

    /// <param name="pricingDate">Date of the price (default today; the submission date when an approved amendment is approved / signed).</param>
    /// <param name="effectiveDate">Effective date of an amendment after signing (default today = preview; the signing date when signed).</param>
    private async Task<Computed> ComputeAsync(long txId, long toPlanId, CancellationToken ct, DateOnly? pricingDate = null, DateOnly? effectiveDate = null)
    {
        var deal = await sales.GetDealAsync(txId, ct) ?? throw new NotFoundException("Giao dịch", txId);
        var today = pricingDate ?? clock.BusinessToday;
        var contract = await contracts.ActiveContractAsync(txId);
        var accepted = deal.AcceptedQuotation ?? throw new BusinessRuleException("SAL_NO_ACCEPTED_QUOTATION", "Giao dịch chưa có báo giá được chấp nhận.");
        var toMethod = await methods.GetAsync(toPlanId, ct);
        // The pricing seam (ADR-090 → ADR-091): the default reproduces the quotation calculator; a configured formula can replace it.
        var reprice = await repricer.RepriceAsync(new RepriceInput(txId, deal.PropertyId, accepted.Id, toPlanId, toMethod?.VersionNo, today), ct);
        var requote = reprice.Requote;
        var fromMethod = await methods.GetAsync(requote.FromPlanId, ct);
        var warnings = new List<string>();
        if (deal.Status == "CONTRACT_SIGNED")
        {
            var c = contract is { Status: "SIGNED" } ? contract
                : throw new BusinessRuleException("PMC_CONTRACT_NOT_SIGNED", "Giao dịch đã ký nhưng không tìm thấy hợp đồng đã ký có hiệu lực.");
            return await AfterSigningAsync(deal, c, reprice, toPlanId, fromMethod, toMethod, effectiveDate ?? clock.BusinessToday, warnings, ct);
        }
        if (!(deal.Status is "HOLD" or "BOOKED" or "DEPOSITED" or "CONTRACT_DRAFTING"))
            throw new BusinessRuleException("PMC_TRANSACTION_NOT_ELIGIBLE", "Chỉ đổi phương thức thanh toán cho giao dịch đang mở có báo giá đã chấp nhận.");
        if (contract is not null && contract.Status != "DRAFT")
            throw new BusinessRuleException("PMC_CONTRACT_NOT_DRAFT",
                "Hợp đồng đang rà soát / chờ duyệt / đã duyệt: trả về nháp hoặc hủy rồi mới đổi phương thức thanh toán.");
        if (contract is not null) warnings.Add($"Hợp đồng nháp {contract.ContractNo} sẽ có phiên bản mới theo phương thức mới khi đề nghị được duyệt.");
        var q = accepted;
        var from = new PmcSide(requote.FromPlanId, fromMethod?.PlanName, q.TotalPrice, q.NetPriceExVat, q.VatAmount, q.MaintenanceFee, q.DiscountTotal,
            ParseQuoteSchedule(requote.FromScheduleJson), fromMethod);
        var to = new PmcSide(toPlanId, toMethod?.PlanName, requote.TotalPrice, requote.NetPriceExVat, requote.VatAmount, requote.MaintenanceFee,
            requote.DiscountTotal, requote.Schedule.Select(s => new PmcInstallment(s.SeqNo, s.LineName, s.Component, s.DueDate, s.DueTermText, s.AmountDue, 0m,
                null)).ToList(), toMethod);
        // ADR-094 (BQ-187): the legal ceilings on the new price (deposit, first payment, before handover / certificate).
        var caps = await LegalCapsAsync(deal.LegalEntityId, deal.ProjectId, today, true, requote.NetPriceExVat, requote.VatAmount, deal.DepositsPaid,
            requote.Schedule.Select(s => new CapItem(s.SeqNo, s.LineName, s.TriggerType, s.Component, s.AmountDue, s.PrincipalExVat, s.Vat)).ToList(),
            false, false, ct);
        var variant = requote.RequiresDiscountApproval && requote.ApproverRole is { } role ? role : PaymentMethodChangeWorkflowHandler.Standard;
        var preview = new PaymentMethodChangePreview(BeforeSigning, deal.TransactionId, deal.TransactionNo, contract?.Id, contract?.ContractNo, contract?.Status,
            from, to, deal.DepositsPaid, today, requote.RequiresDiscountApproval, requote.ApproverRole, variant,
            requote.Policies, warnings, Hash($"{BeforeSigning}|{requote.FromQuotationId}|{contract?.Id}|{requote.Fingerprint}|{RepriceKey(reprice)}"),
            ToPreview(reprice)) { LegalCaps = caps };
        return new Computed(preview, requote.FromQuotationId, requote.Fingerprint, contract, null, reprice);
    }

    private async Task<Computed> AfterSigningAsync(SalesDealInfo deal, ContractService.Row c, RepriceResult reprice, long toPlanId,
        PaymentMethodSummary? fromMethod, PaymentMethodSummary? toMethod, DateOnly effective, List<string> warnings, CancellationToken ct)
    {
        var requote = reprice.Requote;
        // ADR-092 (owner's decision 18/12/2026): the price is recalculated by the new method; when it differs the amendment sets the new contract
        // price. Money already collected / waived stays; only the new unpaid remainder (new total − collected) is re-scheduled.
        var priceChanged = requote.NetPriceExVat != c.ContractValueExVat || requote.VatAmount != c.VatAmount || requote.MaintenanceFee != c.MaintenanceFee
                           || requote.LandValueDeductible != c.LandValueDeductible;
        ContractService.AmendedPrice? newPrice = priceChanged
            ? new(requote.PriceExVat, requote.DiscountTotal, requote.NetPriceExVat, requote.LandValueDeductible, requote.VatAmount, requote.MaintenanceFee)
            : null;
        var (newExVat, newVat, newFee) = priceChanged ? (requote.NetPriceExVat, requote.VatAmount, requote.MaintenanceFee)
            : (c.ContractValueExVat, c.VatAmount, c.MaintenanceFee);
        var newIncVat = priceChanged ? newExVat + newVat : c.ContractValueIncVat;
        var signed = c.SignedDate ?? throw new BusinessRuleException("PMC_CONTRACT_NOT_SIGNED", "Hợp đồng chưa có ngày ký.");
        var current = await collection.CurrentScheduleAsync(c.TransactionId, ct);
        if (current is null || current.ScheduleKind != "CONTRACT" || current.Status != "ACTIVE")
            throw new BusinessRuleException("COL_SCHEDULE_NOT_CONTRACT", "Giao dịch chưa có lịch thanh toán theo hợp đồng đang hiệu lực.");
        var open = current.Installments.Where(i => i.Outstanding > 0 && i.Component is not ("DEPOSIT" or "PRINCIPAL" or "MAINTENANCE_FEE")).ToList();
        if (open.Count > 0)
            throw new BusinessRuleException("PMC_OPEN_OTHER_CHARGES",
                "Lịch hiện tại còn khoản phải thu khác gốc / phí bảo trì (lãi chậm trả, phí cấp sổ…): xử lý các khoản này trước khi đổi phương thức.",
                new Dictionary<string, string[]> { ["installments"] = open.Select(i => i.SeqNo.ToString()).ToArray() });
        var money = current.Installments.Where(i => i.CarriesMoney).ToList();
        decimal Credit(Func<CollectionInstallmentInfo, bool> f) => money.Where(f).Sum(i => i.AmountPaid + i.AmountWaived);
        var principalCredit = Credit(i => i.Component is "DEPOSIT" or "PRINCIPAL");
        var otherCredit = money.Where(i => i.Component is not ("DEPOSIT" or "PRINCIPAL")).GroupBy(i => i.Component)
            .ToDictionary(g => g.Key, g => g.Sum(i => i.AmountPaid + i.AmountWaived));
        var collected = money.Sum(i => i.AmountPaid + i.AmountWaived);
        // ADR-092: a new total below the money already collected would need a refund – not decided by the business, so refused (no refund flow).
        if (priceChanged && (collected > newIncVat + newFee || principalCredit > newIncVat))
            throw new BusinessRuleException("PMC_NEW_TOTAL_BELOW_COLLECTED",
                "Giá trị mới theo phương thức mới thấp hơn số tiền khách đã thanh toán: không đổi được bằng phụ lục (hoàn tiền là quy trình riêng, ngoài "
                + "đổi phương thức). Nên cấu hình công thức chỉ ưu đãi trên phần chưa thanh toán, ví dụ GIA_MOI = DA_THU + (GIA_CU − DA_THU) × (1 − TY_LE_CK) "
                + "với biến hệ thống TRANSACTION.COLLECTED_TO_DATE.",
                new Dictionary<string, string[]>
                {
                    ["newTotal"] = [(newIncVat + newFee).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)],
                    ["collected"] = [collected.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)],
                });
        var schedule = await scheduling.ScheduleAsync(new ContractScheduleRequest(c.ProjectId, c.LegalEntityId, toPlanId, newExVat, newVat,
            newFee, principalCredit, signed), ct);
        // Money already on other components (maintenance fee …) is deducted from the new lines of the same component, in order.
        var items = new List<ContractInstallment>();
        foreach (var i in schedule.Items)
        {
            var it = i;
            if (i.Component != "PRINCIPAL" && otherCredit.TryGetValue(i.Component, out var left) && left > 0)
            {
                var take = Math.Min(left, i.AmountDue);
                otherCredit[i.Component] = left - take;
                it = i with { AmountDue = i.AmountDue - take, CoveredByDeposit = i.AmountDue - take == 0 };
            }
            items.Add(it);
        }
        if (otherCredit.Values.Any(v => v > 0))
            throw new BusinessRuleException("PMC_CREDIT_NOT_ALLOCATABLE",
                "Tiền đã thu của một khoản (phí bảo trì…) lớn hơn khoản tương ứng của phương thức mới: không tự phân bổ được.");
        var maxSeq = money.Count == 0 ? (short)0 : money.Max(i => i.SeqNo);
        var lines = new List<ContractScheduleLine>();
        var newItems = new List<ContractInstallment>();
        short seq = maxSeq;
        foreach (var i in items.Where(i => i.AmountDue > 0))
        {
            seq++;
            // A due date already passed moves to the effective date: the customer cannot be late on a term agreed today (BQ).
            var due = i.DueDate is { } d && d < effective ? effective : i.DueDate;
            lines.Add(new ContractScheduleLine(seq, i.LineName, i.TriggerType, i.Component, due, i.GraceDays, i.AmountDue, i.PrincipalExVat, i.Vat,
                i.MilestoneCode, i.DueTermText));
            newItems.Add(i with { SeqNo = seq, DueDate = due });
        }
        // ADR-094 (BQ-187 / BQ-197): money collected + new installments against the legal ceilings of the NEW contract value (in place of the
        // schedule's own cap check, whose first-payment ceiling has no meaning once the contract is signed). Handover / certificate done: that
        // ceiling no longer applies.
        var handoverDone = current.Installments.Any(i => i.TriggerType == "ON_HANDOVER" && i.DueDate is not null);
        var certificateDone = current.Installments.Any(i => i.TriggerType == "ON_CERTIFICATE" && i.DueDate is not null);
        var caps = await LegalCapsAsync(c.LegalEntityId, c.ProjectId, effective, false, newExVat, newVat, principalCredit,
            lines.Select(l => new CapItem(l.SeqNo, l.Name, l.TriggerType, l.Component, l.AmountDue, l.PrincipalExVat, l.VatAmount)).ToList(),
            handoverDone, certificateDone, ct);
        var paid = collected;
        var expected = c.ContractValueIncVat + c.MaintenanceFee;
        var newExpected = newIncVat + newFee;
        // What the new method collects through the schedule: the (new) contract value, plus the maintenance fee / other lines when it has them.
        var scheduled = newIncVat + schedule.Items.Where(i => i.Component != "PRINCIPAL").Sum(i => i.AmountDue);
        if (lines.Sum(l => l.AmountDue) + paid != scheduled)
            throw new BusinessRuleException("PMC_SCHEDULE_MISMATCH", "Lịch mới cộng tiền đã thu không bằng giá trị hợp đồng – kiểm tra lại lịch hiện tại.",
                new Dictionary<string, string[]> { ["expected"] = [scheduled.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)],
                    ["computed"] = [(lines.Sum(l => l.AmountDue) + paid).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)] });
        var from = new PmcSide(c.PaymentPlanTemplateId, fromMethod?.PlanName, expected, c.ContractValueExVat, c.VatAmount, c.MaintenanceFee, 0m,
            current.Installments.Select(i => new PmcInstallment(i.SeqNo, i.Name, i.Component, i.DueDate, i.DueTermText, i.AmountDue, i.AmountPaid + i.AmountWaived,
                i.Status)).ToList(), fromMethod);
        var toInstallments = money.Select(i => new PmcInstallment(i.SeqNo, i.Name, i.Component, i.DueDate, i.DueTermText, i.AmountDue, i.AmountPaid + i.AmountWaived,
                i.Status)).Concat(lines.Select(l => new PmcInstallment(l.SeqNo, l.Name, l.Component, l.DueDate, l.DueTermText, l.AmountDue, 0m, null))).ToList();
        var to = new PmcSide(toPlanId, toMethod?.PlanName, newExpected, newExVat, newVat, newFee, requote.DiscountTotal, toInstallments, toMethod);
        if (priceChanged)
            warnings.Add($"Giá trị hợp đồng đổi theo phương thức mới: {expected:#,##0} → {newExpected:#,##0}. Số đã thanh toán giữ nguyên; phần còn lại "
                         + $"{newExpected - paid:#,##0} được xếp lại theo phương thức mới. Không phát sinh bút toán.");
        if (money.Any(i => i.Outstanding > 0))
            warnings.Add("Đợt đã thu một phần được giữ nguyên số đã thu; phần còn lại của đợt đó được xếp vào các đợt mới.");
        warnings.Add("Phạt chậm trả đã phát sinh đến trước ngày hiệu lực giữ nguyên; các đợt mới áp dụng chính sách phạt của phương thức mới.");
        var amounts = string.Join(";", lines.Select(l => $"{l.SeqNo}:{l.Component}:{l.AmountDue:0.####}:{l.PrincipalExVat:0.####}:{l.VatAmount:0.####}"));
        var preview = new PaymentMethodChangePreview(AfterSigning, deal.TransactionId, deal.TransactionNo, c.Id, c.ContractNo, c.Status, from, to, paid,
            effective, false, null, PaymentMethodChangeWorkflowHandler.Amendment, requote.Policies, warnings,
            Hash($"{AfterSigning}|{c.Id}|{current.Id}|{paid:0.####}|{c.PaymentPlanTemplateId}|{amounts}|{string.Join(",", schedule.Rules.Select(r => r.VersionId))}|{RepriceKey(reprice)}"
                 + (priceChanged ? $"|price:{newExVat:0.####}:{newVat:0.####}:{newFee:0.####}:{requote.LandValueDeductible:0.####}" : "")),
            ToPreview(reprice)) { LegalCaps = caps, OverdueAtOnce = OverdueAtOnce(lines, clock.BusinessToday) };
        return new Computed(preview, requote.FromQuotationId, null, c, new Amendment(schedule, lines, newItems, newPrice), reprice);
    }

    /// <summary>ADR-094 (BQ-187): the legal ceilings in force on the date, checked on the new price; a breach is refused (PMC_LEGAL_CAP_EXCEEDED).</summary>
    private async Task<PmcCapCheck> LegalCapsAsync(long legalEntityId, long projectId, DateOnly asOf, bool beforeSigning, decimal newExVat, decimal newVat,
        decimal collected, IReadOnlyList<CapItem> items, bool handoverDone, bool certificateDone, CancellationToken ct)
    {
        var caps = await scheduling.LegalCapsAsync(legalEntityId, projectId, asOf, ct);
        var foreign = (await legalEntities.GetAsync(legalEntityId, ct))?.HasForeignInvestment ?? false;
        var check = PaymentLegalCapCheck.Check(caps, foreign, beforeSigning, newExVat, newVat, collected, items, handoverDone, certificateDone);
        PaymentLegalCapCheck.ThrowIfExceeded(check);
        return check;
    }

    /// <summary>ADR-094 (BQ-200): new lines whose due date is before today – overdue as soon as the amendment is recorded (grace still applies).</summary>
    internal static List<PmcOverdueInstallment> OverdueAtOnce(IEnumerable<ContractScheduleLine> lines, DateOnly today) =>
        lines.Where(l => l.DueDate is { } d && d < today)
            .Select(l => new PmcOverdueInstallment(l.SeqNo, l.Name, l.DueDate!.Value, l.AmountDue, today.DayNumber - l.DueDate!.Value.DayNumber, l.GraceDays))
            .ToList();

    private static List<PmcInstallment> ParseQuoteSchedule(string json)
    {
        var items = JsonSerializer.Deserialize<List<QuoteInstallment>>(json, JsonOptions) ?? [];
        return items.Select(i => new PmcInstallment(i.SeqNo, i.LineName, i.Component, i.DueDate, i.DueTermText, i.AmountDue, 0m, null)).ToList();
    }

    private static string RepriceKey(RepriceResult r) => $"{r.RepricerCode}|{r.FormulaCode}|{r.FormulaVersionNo}";

    private static PmcReprice ToPreview(RepriceResult r) => new(r.RepricerCode, r.FormulaCode, r.FormulaVersionNo, r.Explanation, r.PriceLines, r.FormulaTrace);

    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    private async Task<SalesDealInfo> DealAsync(long transactionId, string permission, CancellationToken ct)
    {
        var deal = await sales.GetDealAsync(transactionId, ct);
        if (deal is null || !(await access.ForPermissionAsync(permission, ct)).Allows(deal.ProjectId)) throw new NotFoundException("Giao dịch", transactionId);
        return deal;
    }

    private async Task<Row> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var x = await FirstAsync<Row>($"{Select} WHERE Id = @id AND IsDeleted = 0;", new { id });
        if (x is null || !(await access.ForPermissionAsync(permission, ct)).Allows(x.ProjectId))
            throw new NotFoundException("Đề nghị đổi phương thức thanh toán", id);
        return x;
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private const string Select = """
        SELECT Id, ChangeNo, LegalEntityId, TransactionId, ProjectId, ContractId, Phase, FromQuotationId, FromPlanId, ToPlanId, FromTotalPrice, ToTotalPrice,
               PaidAmount, Reason, ConsentChannel, EvidenceDocumentId, DocumentId, ApprovalVariant, Status, SubmittedBy, SubmittedAt, ApprovedBy, ApprovedAt,
               EffectiveDate, NewQuotationId, NewScheduleId, ContractVersionNo, CloseReason, CreatedBy, CreatedAt, RowVersion, PreviewJson, Fingerprint,
               RepricerCode, FormulaCode, FormulaVersionNo, FormulaSnapshotId, SignedDate, SignedBy, SignedAt, SignedPreviewJson
        FROM ctr.PaymentMethodChange
        """;

    private sealed record Row(long Id, string ChangeNo, long LegalEntityId, long TransactionId, long ProjectId, long? ContractId, string Phase,
        long FromQuotationId, long FromPlanId, long ToPlanId, decimal FromTotalPrice, decimal ToTotalPrice, decimal PaidAmount, string Reason,
        string ConsentChannel, long? EvidenceDocumentId, long? DocumentId, string ApprovalVariant, string Status, long SubmittedBy, DateTime SubmittedAt,
        long? ApprovedBy, DateTime? ApprovedAt, DateOnly? EffectiveDate, long? NewQuotationId, long? NewScheduleId, int? ContractVersionNo,
        string? CloseReason, long? CreatedBy, DateTime CreatedAt, byte[] RowVersion, string PreviewJson, string Fingerprint, string RepricerCode,
        string? FormulaCode, int? FormulaVersionNo, long? FormulaSnapshotId, DateOnly? SignedDate, long? SignedBy, DateTime? SignedAt,
        string? SignedPreviewJson)
    {
        public PaymentMethodChangeDto ToDto()
        {
            using var d = JsonDocument.Parse(PreviewJson);
            return new(Id, ChangeNo, LegalEntityId, TransactionId, ProjectId, ContractId, Phase, FromQuotationId, FromPlanId, ToPlanId, FromTotalPrice,
                ToTotalPrice, PaidAmount, Reason, ConsentChannel, EvidenceDocumentId, DocumentId, ApprovalVariant, Status, SubmittedBy, SubmittedAt, ApprovedBy,
                ApprovedAt, EffectiveDate, NewQuotationId, NewScheduleId, ContractVersionNo, CloseReason, CreatedBy, CreatedAt,
                Convert.ToBase64String(RowVersion), d.RootElement.Clone(), RepricerCode, FormulaCode, FormulaVersionNo, FormulaSnapshotId)
                { SignedDate = SignedDate, SignedBy = SignedBy, SignedAt = SignedAt, SignedPreview = SignedPreviewJson is null ? null : Parse(SignedPreviewJson) };
        }

        private static JsonElement Parse(string json)
        {
            using var d = JsonDocument.Parse(json);
            return d.RootElement.Clone();
        }
    }
}

/// <summary>
/// End of a PAYMENT_METHOD_CHANGE approval. Variants: STANDARD (before signing), the discount approver level of SAL_DISCOUNT_APPROVAL when the
/// recomputed quotation needs one (SALES_MANAGER … BOARD), AMENDMENT (after signing). No return: a rejected request is closed and a new one made.
/// </summary>
/// <remarks>The service is resolved when an outcome arrives: it depends on the workflow engine, which depends on every handler.</remarks>
public sealed class PaymentMethodChangeWorkflowHandler(IServiceProvider services) : IWorkflowDocumentHandler
{
    private PaymentMethodChangeService Changes => services.GetRequiredService<PaymentMethodChangeService>();

    public const string Type = "PAYMENT_METHOD_CHANGE";
    public const string Standard = "STANDARD";
    public const string Amendment = "AMENDMENT";
    /// <summary>Same levels as the quotation discount approval (M09 SalesPolicies.ApprovalLevels).</summary>
    public static readonly string[] DiscountLevels = ["SALES_MANAGER", "SALES_DIRECTOR", "DEPUTY_GENERAL_DIRECTOR", "GENERAL_DIRECTOR", "BOARD"];

    public static WorkflowDocumentType Registration => new(Type, "Duyệt đổi phương thức thanh toán", ContractModule.Code,
        ContractPermissions.PaymentMethodChangeApprove, [Standard, Amendment, .. DiscountLevels], SupportsReturn: false);

    public string DocumentType => Type;

    public Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct) => Changes.ApproveAsync(o, ct);
    public Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => Changes.CloseAsync(o, "REJECT", "REJECTED", ct);
    public Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => Changes.CloseAsync(o, "RETURN", "REJECTED", ct);
    public Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => Changes.CloseAsync(o, "WITHDRAW", "WITHDRAWN", ct);
}
