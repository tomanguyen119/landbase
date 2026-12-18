using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Contract.Contracts;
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
    string ApprovalVariant, IReadOnlyList<SalesRequotePolicy> Policies, IReadOnlyList<string> Warnings, string Fingerprint, PmcReprice Reprice);

/// <summary>How the new price was computed (the <see cref="IPaymentMethodRepricer"/> seam): implementation, configured formula and version (null
/// for the default quotation calculator), price lines before / after and an explanation.</summary>
public sealed record PmcReprice(string RepricerCode, string? FormulaCode, int? FormulaVersionNo, string Explanation, IReadOnlyList<RepricePriceLine> PriceLines);

public sealed record PaymentMethodChangeDto(long Id, string ChangeNo, long LegalEntityId, long TransactionId, long ProjectId, long? ContractId, string Phase,
    long FromQuotationId, long FromPlanId, long ToPlanId, decimal FromTotalPrice, decimal ToTotalPrice, decimal PaidAmount, string Reason,
    string ConsentChannel, long? EvidenceDocumentId, long? DocumentId, string ApprovalVariant, string Status, long SubmittedBy, DateTime SubmittedAt,
    long? ApprovedBy, DateTime? ApprovedAt, DateOnly? EffectiveDate, long? NewQuotationId, long? NewScheduleId, int? ContractVersionNo,
    string? CloseReason, long? CreatedBy, DateTime CreatedAt, string RowVersion, JsonElement Preview, string RepricerCode, string? FormulaCode,
    int? FormulaVersionNo);

/// <summary>
/// Payment method change after the quotation was accepted or the deposit paid (ADR-090, BQ-182): recomputed, compared before / after, approved
/// through workflow PAYMENT_METHOD_CHANGE by someone other than the requester, the creator and the deal's sales person (AI never approves:
/// the approve permission is HumanOnly). The request is created already submitted; it can be withdrawn while pending.
/// </summary>
public sealed class PaymentMethodChangeService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access,
    ISalesContracting sales, ISalesPaymentMethodChange requotes, IPaymentMethodRepricer repricer, IContractScheduling scheduling, ICollectionQuery collection, IPaymentSchedules schedules,
    IPaymentMethodDirectory methods, ContractService contracts, ContractChecker checker, TemplateService templates, IWorkflowEngine workflow,
    IAuditLog audit, IClock clock) : RepositoryBase(db)
{
    public const string Entity = "ctr.PaymentMethodChange";
    public const string BeforeSigning = "BEFORE_SIGNING";
    public const string AfterSigning = "AFTER_SIGNING";
    /// <summary>The default repricer (M09 quotation calculator) – the only one whose result the before-signing path can persist today.</summary>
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
        var computed = await ComputeAsync(txId, toPlanId, ct);
        var p = computed.Preview;
        if (r.EvidenceDocumentId is { } ev) await templates.RequireDocumentAsync(ev, deal.LegalEntityId, "evidenceDocumentId", ct);
        if (r.DocumentId is { } dd) await templates.RequireDocumentAsync(dd, deal.LegalEntityId, "documentId", ct);
        var now = clock.UtcNow;
        try
        {
            var id = await Db.InTransactionAsync(async () =>
            {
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

    /// <summary>The requester (or anyone holding the request permission on the project) withdraws a pending request.</summary>
    public async Task<PaymentMethodChangeDto> WithdrawAsync(long id, PaymentMethodChangeActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.PaymentMethodChangeRequest);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var x = await LoadAsync(id, ContractPermissions.PaymentMethodChangeRequest, ct);
        if (x.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ rút đề nghị đang chờ duyệt.");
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

    // ------------------------------------------------------------------------------------------------------------------ approval side

    /// <summary>Approval (workflow handler, in the engine's transaction): recomputes, refuses a different result, applies by phase.</summary>
    internal async Task ApproveAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var x = await LockAsync(o.DocumentId);
        var deal = await sales.GetDealAsync(x.TransactionId, ct) ?? throw new NotFoundException("Giao dịch", x.TransactionId);
        if (o.ActorUserId == x.CreatedBy || o.ActorUserId == x.SubmittedBy || o.ActorUserId == deal.SalesUserId)
            throw new BusinessRuleException("WF_SELF_APPROVAL", "Người đề nghị / người bán của giao dịch không tự duyệt đổi phương thức thanh toán.");
        var computed = await ComputeAsync(x.TransactionId, x.ToPlanId, ct);
        var p = computed.Preview;
        if (p.Phase != x.Phase || computed.FromQuotationId != x.FromQuotationId || p.Fingerprint != x.Fingerprint)
            throw new ConflictException("Giao dịch, hợp đồng, giá hoặc tiền đã thu đã thay đổi sau khi trình: kết quả tính lại khác – từ chối rồi lập đề nghị mới.",
                "PMC_STALE");
        var now = clock.UtcNow;
        var effective = clock.BusinessToday;
        long? newQuotationId = null, newScheduleId = null;
        int? versionNo = null;
        if (x.Phase == BeforeSigning)
        {
            // The new quotation is persisted from the quotation calculator; a configured formula (ADR-091) needs its own persistence first.
            if (computed.Reprice.RepricerCode != DefaultRepricerCode)
                throw new BusinessRuleException("PMC_REPRICER_NOT_APPLICABLE",
                    "Giá mới được tính bằng công thức cấu hình: chưa hỗ trợ lập báo giá thay thế từ kết quả này (ADR-091).");
            newQuotationId = await requotes.ReplaceAcceptedQuotationAsync(x.TransactionId, x.FromQuotationId, x.ToPlanId, computed.QuoteFingerprint!, x.ChangeNo,
                x.SubmittedBy, o.ActorUserId, x.ConsentChannel, x.EvidenceDocumentId, ct);
            if (await contracts.ActiveContractAsync(x.TransactionId) is { } c)
                versionNo = await contracts.ApplyPaymentMethodChangeAsync(c.Id, x.ChangeNo, x.DocumentId, ct);
        }
        else
        {
            var c = computed.Contract!;
            var a = computed.Amendment!;
            await checker.RequireDepositOffsetAsync(c.LegalEntityId, c.ProjectId, effective, ct);
            newScheduleId = await schedules.AmendContractScheduleAsync(new ContractScheduleAmendment(c.TransactionId, c.Id, c.ContractNo, x.ChangeNo,
                c.LegalEntityId, c.ProjectId, effective, a.Lines, x.ToPlanId, a.Schedule.PaymentMethodName, a.Schedule.PenaltyPolicyId), ct);
            versionNo = await contracts.InsertAmendmentVersionAsync(c, x.Id, x.ChangeNo, x.DocumentId, x.ToPlanId, a.Schedule, a.Items, p.PaidAmount, ct);
        }
        if (await ExecAsync("""
                UPDATE ctr.PaymentMethodChange SET Status = 'APPROVED', ApprovedBy = @ActorUserId, ApprovedAt = @now, EffectiveDate = @effective,
                    NewQuotationId = @newQuotationId, NewScheduleId = @newScheduleId, ContractVersionNo = @versionNo, UpdatedAt = SYSUTCDATETIME(),
                    UpdatedBy = @ActorUserId
                WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
                """, new { o.ActorUserId, now, effective, newQuotationId, newScheduleId, versionNo, x.Id }) == 0)
            throw new ConcurrencyConflictException();
        await audit.WriteAsync("APPROVE", Entity, x.Id, before: new { x.Status },
            after: new { Status = "APPROVED", effective, newQuotationId, newScheduleId, versionNo, o.Comment, WorkflowInstanceId = o.InstanceId },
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

    private async Task<Row> LockAsync(long id)
    {
        var x = await FirstAsync<Row>($"{Select} WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;", new { id })
                ?? throw new NotFoundException("Đề nghị đổi phương thức thanh toán", id);
        if (x.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Đề nghị không ở trạng thái chờ duyệt.");
        return x;
    }

    // ------------------------------------------------------------------------------------------------------------------ computation

    private sealed record Amendment(ContractSchedule Schedule, IReadOnlyList<ContractScheduleLine> Lines, IReadOnlyList<ContractInstallment> Items);

    private sealed record Computed(PaymentMethodChangePreview Preview, long FromQuotationId, string? QuoteFingerprint, ContractService.Row? Contract,
        Amendment? Amendment, RepriceResult Reprice);

    private async Task<Computed> ComputeAsync(long txId, long toPlanId, CancellationToken ct)
    {
        var deal = await sales.GetDealAsync(txId, ct) ?? throw new NotFoundException("Giao dịch", txId);
        var today = clock.BusinessToday;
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
            return await AfterSigningAsync(deal, c, reprice, toPlanId, fromMethod, toMethod, today, warnings, ct);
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
        var variant = requote.RequiresDiscountApproval && requote.ApproverRole is { } role ? role : PaymentMethodChangeWorkflowHandler.Standard;
        var preview = new PaymentMethodChangePreview(BeforeSigning, deal.TransactionId, deal.TransactionNo, contract?.Id, contract?.ContractNo, contract?.Status,
            from, to, deal.DepositsPaid, today, requote.RequiresDiscountApproval, requote.ApproverRole, variant,
            requote.Policies, warnings, Hash($"{BeforeSigning}|{requote.FromQuotationId}|{contract?.Id}|{requote.Fingerprint}|{RepriceKey(reprice)}"),
            ToPreview(reprice));
        return new Computed(preview, requote.FromQuotationId, requote.Fingerprint, contract, null, reprice);
    }

    private async Task<Computed> AfterSigningAsync(SalesDealInfo deal, ContractService.Row c, RepriceResult reprice, long toPlanId,
        PaymentMethodSummary? fromMethod, PaymentMethodSummary? toMethod, DateOnly effective, List<string> warnings, CancellationToken ct)
    {
        var requote = reprice.Requote;
        // The contract price stays (BQ: a change of price after signing is a different amendment, not handled here).
        if (requote.NetPriceExVat != c.ContractValueExVat || requote.VatAmount != c.VatAmount || requote.MaintenanceFee != c.MaintenanceFee
            || requote.LandValueDeductible != c.LandValueDeductible)
            throw new BusinessRuleException("PMC_PRICE_CHANGED_AFTER_SIGNING",
                "Phương thức mới làm đổi giá trị hợp đồng đã ký (chiết khấu / chính sách khác): chưa hỗ trợ đổi giá bằng phụ lục.",
                new Dictionary<string, string[]>
                {
                    ["contractValueIncVat"] = [c.ContractValueIncVat.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)],
                    ["newValueIncVat"] = [(requote.NetPriceExVat + requote.VatAmount).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)],
                });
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
        var schedule = await scheduling.ScheduleAsync(new ContractScheduleRequest(c.ProjectId, c.LegalEntityId, toPlanId, c.ContractValueExVat, c.VatAmount,
            c.MaintenanceFee, principalCredit, signed), ct);
        if (!schedule.CapsPassed)
            throw new BusinessRuleException("COL_CAP_EXCEEDED", "Lịch thanh toán theo phương thức mới vượt trần thu tiền (COL_PAYMENT_CAPS).",
                new Dictionary<string, string[]> { ["caps"] = schedule.Caps.Where(x => !x.Passed).Select(x => x.Code).ToArray() });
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
        var paid = money.Sum(i => i.AmountPaid + i.AmountWaived);
        var expected = c.ContractValueIncVat + c.MaintenanceFee;
        // What the new method collects through the schedule: the contract value, plus the maintenance fee / other lines when it has them.
        var scheduled = c.ContractValueIncVat + schedule.Items.Where(i => i.Component != "PRINCIPAL").Sum(i => i.AmountDue);
        if (lines.Sum(l => l.AmountDue) + paid != scheduled)
            throw new BusinessRuleException("PMC_SCHEDULE_MISMATCH", "Lịch mới cộng tiền đã thu không bằng giá trị hợp đồng – kiểm tra lại lịch hiện tại.",
                new Dictionary<string, string[]> { ["expected"] = [scheduled.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)],
                    ["computed"] = [(lines.Sum(l => l.AmountDue) + paid).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)] });
        var from = new PmcSide(c.PaymentPlanTemplateId, fromMethod?.PlanName, expected, c.ContractValueExVat, c.VatAmount, c.MaintenanceFee, 0m,
            current.Installments.Select(i => new PmcInstallment(i.SeqNo, i.Name, i.Component, i.DueDate, i.DueTermText, i.AmountDue, i.AmountPaid + i.AmountWaived,
                i.Status)).ToList(), fromMethod);
        var toInstallments = money.Select(i => new PmcInstallment(i.SeqNo, i.Name, i.Component, i.DueDate, i.DueTermText, i.AmountDue, i.AmountPaid + i.AmountWaived,
                i.Status)).Concat(lines.Select(l => new PmcInstallment(l.SeqNo, l.Name, l.Component, l.DueDate, l.DueTermText, l.AmountDue, 0m, null))).ToList();
        var to = new PmcSide(toPlanId, toMethod?.PlanName, expected, c.ContractValueExVat, c.VatAmount, c.MaintenanceFee, requote.DiscountTotal, toInstallments,
            toMethod);
        if (money.Any(i => i.Outstanding > 0))
            warnings.Add("Đợt đã thu một phần được giữ nguyên số đã thu; phần còn lại của đợt đó được xếp vào các đợt mới.");
        warnings.Add("Phạt chậm trả đã phát sinh đến trước ngày hiệu lực giữ nguyên; các đợt mới áp dụng chính sách phạt của phương thức mới.");
        var amounts = string.Join(";", lines.Select(l => $"{l.SeqNo}:{l.Component}:{l.AmountDue:0.####}:{l.PrincipalExVat:0.####}:{l.VatAmount:0.####}"));
        var preview = new PaymentMethodChangePreview(AfterSigning, deal.TransactionId, deal.TransactionNo, c.Id, c.ContractNo, c.Status, from, to, paid,
            effective, false, null, PaymentMethodChangeWorkflowHandler.Amendment, requote.Policies, warnings,
            Hash($"{AfterSigning}|{c.Id}|{current.Id}|{paid:0.####}|{c.PaymentPlanTemplateId}|{amounts}|{string.Join(",", schedule.Rules.Select(r => r.VersionId))}|{RepriceKey(reprice)}"),
            ToPreview(reprice));
        return new Computed(preview, requote.FromQuotationId, null, c, new Amendment(schedule, lines, newItems), reprice);
    }

    private static List<PmcInstallment> ParseQuoteSchedule(string json)
    {
        var items = JsonSerializer.Deserialize<List<QuoteInstallment>>(json, JsonOptions) ?? [];
        return items.Select(i => new PmcInstallment(i.SeqNo, i.LineName, i.Component, i.DueDate, i.DueTermText, i.AmountDue, 0m, null)).ToList();
    }

    private static string RepriceKey(RepriceResult r) => $"{r.RepricerCode}|{r.FormulaCode}|{r.FormulaVersionNo}";

    private static PmcReprice ToPreview(RepriceResult r) => new(r.RepricerCode, r.FormulaCode, r.FormulaVersionNo, r.Explanation, r.PriceLines);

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
               RepricerCode, FormulaCode, FormulaVersionNo
        FROM ctr.PaymentMethodChange
        """;

    private sealed record Row(long Id, string ChangeNo, long LegalEntityId, long TransactionId, long ProjectId, long? ContractId, string Phase,
        long FromQuotationId, long FromPlanId, long ToPlanId, decimal FromTotalPrice, decimal ToTotalPrice, decimal PaidAmount, string Reason,
        string ConsentChannel, long? EvidenceDocumentId, long? DocumentId, string ApprovalVariant, string Status, long SubmittedBy, DateTime SubmittedAt,
        long? ApprovedBy, DateTime? ApprovedAt, DateOnly? EffectiveDate, long? NewQuotationId, long? NewScheduleId, int? ContractVersionNo,
        string? CloseReason, long? CreatedBy, DateTime CreatedAt, byte[] RowVersion, string PreviewJson, string Fingerprint, string RepricerCode,
        string? FormulaCode, int? FormulaVersionNo)
    {
        public PaymentMethodChangeDto ToDto()
        {
            using var d = JsonDocument.Parse(PreviewJson);
            return new(Id, ChangeNo, LegalEntityId, TransactionId, ProjectId, ContractId, Phase, FromQuotationId, FromPlanId, ToPlanId, FromTotalPrice,
                ToTotalPrice, PaidAmount, Reason, ConsentChannel, EvidenceDocumentId, DocumentId, ApprovalVariant, Status, SubmittedBy, SubmittedAt, ApprovedBy,
                ApprovedAt, EffectiveDate, NewQuotationId, NewScheduleId, ContractVersionNo, CloseReason, CreatedBy, CreatedAt,
                Convert.ToBase64String(RowVersion), d.RootElement.Clone(), RepricerCode, FormulaCode, FormulaVersionNo);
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
