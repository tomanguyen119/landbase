using System.Text.Json;
using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Sales;

/// <summary>Inputs of a quotation. Amounts are never part of it: the calculator of M06 computes every number (03 §2.4).</summary>
public sealed record QuotationInput(long? PropertyId, long? PaymentPlanTemplateId, long? CustomerId, long? TransactionId, DateOnly? ExpectedSignDate,
    Dictionary<string, decimal>? ManualValues);
public sealed record QuotationActionRequest(string? RowVersion, string? Reason = null);
public sealed record QuotationAcceptRequest(string? RowVersion, string? AcceptanceChannel, long? EvidenceDocumentId);
public sealed record QuotationListQuery(long? TransactionId, long? PropertyId, string? Status, int Page = 1, int PageSize = 20);

public sealed record QuotationPreview(QuotePricing Pricing, DiscountDecision? DiscountApproval, int? ValidityHours, IReadOnlyList<string> Warnings)
{
    /// <summary>The chosen payment method and its late-penalty terms, read-only (ADR-089).</summary>
    public PaymentMethodSummary? PaymentMethod { get; init; }
    /// <summary>The payment method's price formula that set the price (ADR-092), with its step trace; nothing stored.</summary>
    public QuotationPriceFormulaDto? PriceFormula { get; init; }
}

/// <summary>
/// How the price of a quotation came from the payment method's formula (ADR-092): code and version used, the price after discount ex VAT it gave,
/// the price list − sales policies gave (known on a preview), the stored evaluation snapshot (a saved quotation) or the step trace (a preview).
/// </summary>
public sealed record QuotationPriceFormulaDto(string Code, int VersionNo, decimal NetPriceExVat, decimal? PolicyNetPriceExVat, long? SnapshotId,
    IReadOnlyDictionary<string, FormulaInputValue>? Inputs = null, IReadOnlyList<FormulaTraceStep>? Trace = null)
{
    public static QuotationPriceFormulaDto? Of(QuotePriceFormula? f) =>
        f is null ? null : new(f.Code, f.VersionNo, f.Value, f.PolicyNetPriceExVat, null, f.Inputs, f.Trace)
            { AboveListPct = f.AboveListPct, SurchargeAccounting = f.SurchargeAccounting };

    /// <summary>ADR-094 (BQ-198): % above the list price when the tenant allows it (PROP_PRICE_FORMULA_SETTINGS), and how the surcharge is booked
    /// (information for the accountant; nothing is posted).</summary>
    public decimal? AboveListPct { get; init; }
    public string? SurchargeAccounting { get; init; }
}

public sealed record QuotationListItem(long Id, string QuotationNo, long? TransactionId, long ProjectId, long PropertyId, long? CustomerId, decimal TotalPrice,
    decimal DiscountTotal, string Status, bool RequiresApproval, DateTime ValidUntil, bool IsExpired, DateTime CreatedAt);

public sealed record QuotationDto(long Id, string QuotationNo, long LegalEntityId, long? TransactionId, long ProjectId, long PropertyId, string? PropertyCode,
    long? CustomerId, string? CustomerName, long PriceListLineId, long PaymentPlanTemplateId, decimal PriceExVat, decimal DiscountTotal,
    decimal DiscountPctOfList, decimal NetPriceExVat, decimal LandValueDeductible, decimal VatAmount, decimal MaintenanceFee, decimal TotalPrice,
    DateOnly? ExpectedSignDate, JsonElement Input, JsonElement Schedule, JsonElement CapCheck, JsonElement RuleVersions, string CalcEngineVersion,
    DateTime CalculatedAt, DateTime ValidUntil, bool IsExpired, bool RequiresApproval, string? ApproverRole, long? IssuedBy, DateTime? IssuedAt,
    long? ApprovedBy, DateTime? ApprovedAt, DateTime? AcceptedAt, long? AcceptedBy, string? AcceptedChannel, long? AcceptanceEvidenceDocumentId,
    string? CancelReason, string Status, long? CreatedBy, DateTime CreatedAt, IReadOnlyList<QuotationPolicyLineDto> PolicyLines, string RowVersion)
{
    /// <summary>The chosen payment method and its late-penalty terms, read-only (ADR-089).</summary>
    public PaymentMethodSummary? PaymentMethod { get; init; }
    /// <summary>The payment method's price formula that set the price, with the evaluation snapshot (ADR-092); null = not priced by a formula.</summary>
    public QuotationPriceFormulaDto? PriceFormula { get; init; }
}

/// <param name="Detail">Why the policy was (not) applied, in words (ADR-083).</param>
/// <param name="Benefit">Terms of a gift / interest support / fee waiver (ADR-083) – a commitment or a cost, never a deduction from the price.</param>
public sealed record QuotationPolicyLineDto(long SalesPolicyId, string PolicyCode, int PolicyVersionNo, int ApplyOrder, string Effect, string Result,
    decimal? BaseAmount, decimal Amount, bool Capped, bool Manual, string Description, string? Detail = null, string? StackGroup = null,
    string? BenefitKind = null, JsonElement? Benefit = null, short? InstallmentSeqNo = null, short? DisplaySeqNo = null, bool IsConditional = false,
    string? ConditionNote = null);

/// <summary>
/// M09 quotations (03 §2.4, 06 §3.10). The price is computed by M06's calculator on every save and again at issue (a draft is never trusted):
/// a different result updates the draft and answers 409 SAL_QUOTATION_STALE_PRICE so the sales person confirms the new numbers. The discount
/// tier of SAL_DISCOUNT_APPROVAL decides whether a person (workflow QUOTATION_DISCOUNT, variant = approver role, creator and the deal's sales
/// person excluded) must approve before the quotation is issued. Acceptance fixes the quotation on the transaction; expired or price-stale
/// quotations cannot be accepted.
/// </summary>
public sealed class QuotationService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IPropertySalesDirectory properties,
    IQuotationPricing pricing, ICustomerDirectory customers, TransactionService transactions, IBusinessRules rules, IWorkflowEngine workflow,
    IOutbox outbox, IAuditLog audit, IClock clock, PromotionLedger promotions, PromotionFacts promotionFacts, IPaymentMethodDirectory methods,
    IFormulaEngine formulas, SalesRuleGate ruleGate)
    : RepositoryBase(db), ISalesPaymentMethodChange
{
    public const string Entity = "sal.Quotation";

    public async Task<QuotationPreview> CalculateAsync(QuotationInput r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.QuotationCreate);
        var ctx = await ContextAsync(r, forDraft: false, ct);
        var priced = await pricing.PriceAsync(ctx.Request, ct);
        var warnings = new List<string>();
        DiscountDecision? decision = null;
        var discountRule = await rules.ResolveAsync(SalesRules.DiscountApproval, new RuleScope(priced.LegalEntityId, priced.ProjectId), ctx.Today, ct);
        if (discountRule is null) warnings.Add($"{SalesRules.DiscountApproval} chưa được duyệt: chưa lưu/phát hành được báo giá.");
        else decision = Decide(SalesPolicies.ParseDiscount(discountRule.ValueJson), priced);
        var validity = await rules.ResolveAsync(SalesRules.QuotationPolicy, new RuleScope(priced.LegalEntityId, priced.ProjectId), ctx.Today, ct);
        if (validity is null) warnings.Add($"{SalesRules.QuotationPolicy} chưa được duyệt: chưa xác định được thời hạn báo giá.");
        if (!priced.CapsPassed) warnings.Add("Lịch thanh toán vượt trần thu tiền (COL_PAYMENT_CAPS).");
        if (decision?.ExceedsLimit == true) warnings.Add("Chiết khấu vượt bậc cao nhất của SAL_DISCOUNT_APPROVAL.");
        if (priced.ExceedsMaxTotal)
            warnings.Add($"Tổng chiết khấu vượt mức tối đa {priced.MaxTotalDiscountPct:0.##}% của PROP_PROMOTION_STACKING: cần cấp duyệt {priced.ExceedApproverRole}.");
        return new QuotationPreview(priced, decision, validity is null ? null : SalesPolicies.ParseQuotationValidityHours(validity.ValueJson), warnings)
            { PaymentMethod = await methods.GetAsync(priced.PaymentPlanTemplateId, ct), PriceFormula = QuotationPriceFormulaDto.Of(priced.PriceFormula) };
    }

    public async Task<QuotationDto> CreateAsync(QuotationInput r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.QuotationCreate);
        var ctx = await ContextAsync(r, forDraft: true, ct);
        var computed = await ComputeAsync(ctx, ct);
        var id = await Db.InTransactionAsync(async () =>
        {
            var no = $"BG{await ScalarAsync<long>("SELECT NEXT VALUE FOR sal.QuotationNo;"):00000000}";
            var newId = await ScalarAsync<long>("""
                INSERT INTO sal.Quotation (TenantId, LegalEntityId, QuotationNo, TransactionId, ProjectId, PropertyId, CustomerId, PriceListLineId,
                    PaymentPlanTemplateId, PriceExVat, DiscountTotal, DiscountPctOfList, NetPriceExVat, LandValueDeductible, VatAmount, MaintenanceFee, TotalPrice,
                    ExpectedSignDate, InputJson, ScheduleJson, CapCheckJson, RuleVersionsJson, CalcEngineVersion, CalculatedAt, ValidUntil, RequiresApproval,
                    ApproverRole, Status, CreatedBy, PriceFormulaCode, PriceFormulaVersionId, PriceFormulaVersionNo)
                OUTPUT INSERTED.Id
                VALUES (@TenantId, @LegalEntityId, @no, @TransactionId, @ProjectId, @PropertyId, @CustomerId, @PriceListLineId, @PaymentPlanTemplateId, @PriceExVat,
                    @DiscountTotal, @DiscountPctOfList, @NetPriceExVat, @LandValueDeductible, @VatAmount, @MaintenanceFee, @TotalPrice, @ExpectedSignDate,
                    @InputJson, @ScheduleJson, @CapCheckJson, @RuleVersionsJson, @CalcEngineVersion, @now, @ValidUntil, @RequiresApproval, @ApproverRole,
                    'DRAFT', @UserId, @PriceFormulaCode, @PriceFormulaVersionId, @PriceFormulaVersionNo);
                """, Params(computed, new { me.TenantId, no, ctx.TransactionId, ctx.CustomerId, ctx.ExpectedSignDate, me.UserId }));
            await InsertLinesAsync(newId, computed.Pricing);
            await StorePriceFormulaAsync(newId, computed, ct);
            await audit.WriteAsync("CREATE", Entity, newId, after: new { no, ctx.TransactionId, computed.Pricing.PropertyId, computed.Pricing.TotalPrice,
                computed.Pricing.DiscountTotal, computed.Decision.RequiresApproval }, legalEntityId: computed.Pricing.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<QuotationDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.QuotationView);
        var q = await LoadAsync(id, SalesPermissions.QuotationView, ct);
        var lines = (await QueryAsync<LineRow>("""
            SELECT SalesPolicyId, PolicyCode, PolicyVersionNo, CAST(ApplyOrder AS int) AS ApplyOrder, Effect, Result, BaseAmount, Amount, Capped, Manual, Description,
                   Detail, StackGroup, BenefitKind, BenefitJson, InstallmentSeqNo, DisplaySeqNo, IsConditional, ConditionNote
            FROM sal.QuotationPolicyLine WHERE QuotationId = @id ORDER BY ApplyOrder, Id;
            """, new { id })).Select(l => l.ToDto()).ToList();
        var code = (await properties.CodesAsync([q.PropertyId], ct)).GetValueOrDefault(q.PropertyId);
        var name = q.CustomerId is { } cid ? (await customers.NamesAsync([cid], ct)).GetValueOrDefault(cid) : null;
        return q.ToDto(code, name, lines, clock.UtcNow) with
        {
            PaymentMethod = await methods.GetAsync(q.PaymentPlanTemplateId, ct),
            PriceFormula = q.PriceFormulaCode is { } fc ? new QuotationPriceFormulaDto(fc, q.PriceFormulaVersionNo ?? 0, q.NetPriceExVat, null, q.PriceFormulaSnapshotId) : null,
        };
    }

    public async Task<PagedResult<QuotationListItem>> ListAsync(QuotationListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.QuotationView);
        var scope = await access.ForPermissionAsync(SalesPermissions.QuotationView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var p = new
        {
            q.TransactionId, q.PropertyId, status = q.Status?.Trim().ToUpperInvariant() is { Length: > 0 } s ? s : null, now = clock.UtcNow, all = scope.All,
            projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size,
        };
        const string where = """
            FROM sal.Quotation q
            WHERE q.IsDeleted = 0 AND (@all = 1 OR q.ProjectId IN @projectIds) AND (@TransactionId IS NULL OR q.TransactionId = @TransactionId)
              AND (@PropertyId IS NULL OR q.PropertyId = @PropertyId) AND (@status IS NULL OR q.Status = @status)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {where};", p);
        var items = (await QueryAsync<QuotationListItem>($"""
            SELECT q.Id, q.QuotationNo, q.TransactionId, q.ProjectId, q.PropertyId, q.CustomerId, q.TotalPrice, q.DiscountTotal, q.Status, q.RequiresApproval,
                   q.ValidUntil, CAST(CASE WHEN q.Status IN ('DRAFT','PENDING_APPROVAL','ISSUED') AND q.ValidUntil < @now THEN 1 ELSE 0 END AS bit) AS IsExpired,
                   q.CreatedAt
            {where}
            ORDER BY q.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;
            """, p)).ToList();
        return new PagedResult<QuotationListItem>(items, page, size, total);
    }

    /// <summary>DRAFT → ISSUED, or → PENDING_APPROVAL when the discount needs a person. Recomputed first; a different result is stale (409).</summary>
    public async Task<QuotationDto> IssueAsync(long id, QuotationActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.QuotationCreate);
        var rv = Input.RowVersion(r.RowVersion);
        var q = await LoadAsync(id, SalesPermissions.QuotationCreate, ct);
        if (q.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ phát hành báo giá nháp.");
        var input = JsonSerializer.Deserialize<QuotationInput>(q.InputJson, JsonOptions)!;
        var ctx = await ContextAsync(input, forDraft: true, ct);
        var computed = await ComputeAsync(ctx, ct);
        // LD-060 (ADR-124) SAL.DISCOUNT.APPLY, after SAL_DISCOUNT_APPROVAL / PROP_PROMOTION_STACKING (core first): BLOCK refuses here (nothing
        // written); REQUIRE_APPROVAL (configured or fail-closed) sends the quotation to the existing workflow QUOTATION_DISCOUNT; WARN is audited.
        var rulesDecision = await EvaluateDiscountRulesAsync(q, computed.Pricing, ct);
        var decision = ApplyRules(computed.Decision, rulesDecision);
        var now = clock.UtcNow;
        var stale = await Db.InTransactionAsync(async () =>
        {
            var current = await FirstAsync<QRow>($"{Select} WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;", new { id });
            if (current is null || current.Status != "DRAFT" || !current.RowVersion.SequenceEqual(rv)) throw new ConcurrencyConflictException();
            if (!SameNumbers(current, computed))
            {
                await ExecAsync("""
                    UPDATE sal.Quotation SET PriceListLineId = @PriceListLineId, PriceExVat = @PriceExVat, DiscountTotal = @DiscountTotal,
                        DiscountPctOfList = @DiscountPctOfList, NetPriceExVat = @NetPriceExVat, LandValueDeductible = @LandValueDeductible, VatAmount = @VatAmount,
                        MaintenanceFee = @MaintenanceFee, TotalPrice = @TotalPrice, ScheduleJson = @ScheduleJson, CapCheckJson = @CapCheckJson,
                        RuleVersionsJson = @RuleVersionsJson, CalcEngineVersion = @CalcEngineVersion, CalculatedAt = @now, ValidUntil = @ValidUntil,
                        RequiresApproval = @RequiresApproval, ApproverRole = @ApproverRole, PriceFormulaCode = @PriceFormulaCode,
                        PriceFormulaVersionId = @PriceFormulaVersionId, PriceFormulaVersionNo = @PriceFormulaVersionNo, PriceFormulaSnapshotId = NULL,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT';
                    DELETE FROM sal.QuotationPolicyLine WHERE QuotationId = @id;
                    """, Params(computed, new { id, me.UserId }));
                await InsertLinesAsync(id, computed.Pricing);
                await StorePriceFormulaAsync(id, computed, ct);
                await audit.WriteAsync("RECALCULATE", Entity, id, before: new { current.TotalPrice, current.DiscountTotal },
                    after: new { computed.Pricing.TotalPrice, computed.Pricing.DiscountTotal }, legalEntityId: current.LegalEntityId, ct: ct);
                return true;
            }
            var validUntil = now.AddHours(computed.ValidityHours);
            if (current.TransactionId is { } reserveTx && ctx.CustomerId is { } reserveCustomer)
                await promotions.ReserveAsync(me.TenantId, current.LegalEntityId, id, reserveTx, reserveCustomer, computed.Pricing, validUntil, me.UserId);
            if (decision.RequiresApproval)
            {
                await ExecAsync("""
                    UPDATE sal.Quotation SET Status = 'PENDING_APPROVAL', ValidUntil = @validUntil, ApproverRole = @role, IssuedBy = @UserId,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT';
                    """, new { id, validUntil, role = decision.ApproverRole, me.UserId });
                var excluded = new List<long> { current.CreatedBy ?? me.UserId };
                if (ctx.SalesUserId is { } su) excluded.Add(su);
                await workflow.SubmitAsync(new WorkflowSubmission(QuotationWorkflowHandler.Type, id,
                    $"Báo giá {current.QuotationNo}: chiết khấu {computed.Pricing.DiscountPctOfList:0.##}%", current.QuotationNo, computed.Pricing.TotalPrice,
                    current.LegalEntityId, decision.ApproverRole, excluded.Distinct().ToList()), ct);
            }
            else
                await ExecAsync("""
                    UPDATE sal.Quotation SET Status = 'ISSUED', ValidUntil = @validUntil, IssuedBy = @UserId, IssuedAt = @now, UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT';
                    """, new { id, validUntil, now, me.UserId });
            await RecordRulesAsync(id, computed, ct);
            await ruleGate.RecordAsync(rulesDecision, Entity, id, current.LegalEntityId, ct,
                SalesRuleGate.RequiresApproval(rulesDecision) ? $"{QuotationWorkflowHandler.Type}:{decision.ApproverRole}" : null);
            await audit.WriteAsync(decision.RequiresApproval ? "SUBMIT" : "ISSUE", Entity, id, before: new { Status = "DRAFT" },
                after: new { Status = decision.RequiresApproval ? "PENDING_APPROVAL" : "ISSUED", validUntil, decision.ApproverRole },
                legalEntityId: current.LegalEntityId, ct: ct);
            return false;
        }, ct: ct);
        if (stale)
            throw new SalesConflictException("SAL_QUOTATION_STALE_PRICE", "Giá/chính sách đã thay đổi: báo giá nháp được tính lại, kiểm tra rồi phát hành lại.",
                new Dictionary<string, string[]> { ["totalPrice"] = [computed.Pricing.TotalPrice.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)] });
        return await GetAsync(id, ct);
    }

    /// <summary>ISSUED → ACCEPTED on the transaction (once); other issued quotations of the transaction become SUPERSEDED.</summary>
    public async Task<QuotationDto> AcceptAsync(long id, QuotationAcceptRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.QuotationAccept);
        var rv = Input.RowVersion(r.RowVersion);
        var channel = Input.OneOf(r.AcceptanceChannel, "acceptanceChannel", SalesStatus.AcceptChannels);
        var q = await LoadAsync(id, SalesPermissions.QuotationAccept, ct);
        if (q.Status != "ISSUED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ chấp nhận báo giá đã phát hành.");
        var txId = q.TransactionId ?? throw new BusinessRuleException("SAL_QUOTATION_NO_TRANSACTION",
            "Báo giá tham khảo (không gắn giao dịch) không chấp nhận được – giữ chỗ rồi lập báo giá cho giao dịch.");
        var now = clock.UtcNow;
        if (q.ValidUntil < now)
        {
            await Db.InTransactionAsync(async () =>
            {
                await ExecAsync("UPDATE sal.Quotation SET Status = 'EXPIRED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @id AND Status = 'ISSUED';",
                    new { id, me.UserId });
                await audit.WriteAsync("EXPIRE", Entity, id, before: new { q.Status }, after: new { Status = "EXPIRED" }, legalEntityId: q.LegalEntityId, ct: ct);
            }, ct: ct);
            throw new BusinessRuleException("SAL_QUOTATION_EXPIRED", "Báo giá đã hết hạn – lập báo giá mới.");
        }
        if (await pricing.ActivePriceLineIdAsync(q.PropertyId, ct) != q.PriceListLineId)
            throw new BusinessRuleException("SAL_QUOTATION_STALE_PRICE", "Bảng giá của căn đã đổi sau khi phát hành báo giá – lập báo giá mới.");
        var t = await transactions.LoadAsync(txId, SalesPermissions.TransactionView, ct);
        if (!SalesStatus.PreContract.Contains(t.Status))
            throw new BusinessRuleException("SAL_TRANSACTION_NOT_ACTIVE", "Giao dịch không còn ở giai đoạn giữ chỗ / đặt cọc.");
        if (t.AcceptedQuotationId is not null)
            throw new BusinessRuleException("SAL_QUOTATION_ALREADY_ACCEPTED", "Giao dịch đã có báo giá được chấp nhận.");
        if (q.CustomerId != t.PrimaryCustomerId)
            throw new BusinessRuleException("SAL_QUOTATION_CUSTOMER_MISMATCH", "Báo giá lập cho khách hàng khác với khách của giao dịch.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE sal.Quotation SET Status = 'ACCEPTED', AcceptedAt = @now, AcceptedBy = @UserId, AcceptedChannel = @channel,
                        AcceptanceEvidenceDocumentId = @EvidenceDocumentId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'ISSUED' AND RowVersion = @rv;
                    """, new { id, now, me.UserId, channel, r.EvidenceDocumentId, rv }) == 0)
                throw new ConcurrencyConflictException();
            if (await ExecAsync("""
                    UPDATE sal.[Transaction] SET AcceptedQuotationId = @id, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @txId AND AcceptedQuotationId IS NULL AND Status IN ('HOLD','BOOKED','DEPOSITED');
                    """, new { id, txId, me.UserId }) == 0)
                throw new ConflictException("Giao dịch đã thay đổi. Tải lại rồi thử lại.", "SAL_TRANSACTION_STALE");
            await ExecAsync("""
                UPDATE sal.Quotation SET Status = 'SUPERSEDED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE TransactionId = @txId AND Id <> @id AND Status = 'ISSUED';
                """, new { txId, id, me.UserId });
            await promotions.PinAcceptedAsync(id, txId, me.UserId);
            await audit.WriteAsync("ACCEPT", Entity, id, before: new { q.Status }, after: new { Status = "ACCEPTED", channel, r.EvidenceDocumentId, txId },
                legalEntityId: q.LegalEntityId, ct: ct);
            await outbox.EnqueueAsync(new QuotationAccepted(me.TenantId, q.LegalEntityId, id, q.QuotationNo, txId, q.PropertyId, q.TotalPrice, now), ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>An issued reference quotation checked and re-priced for a direct deposit offer (LD-060 gap G-C).</summary>
    internal sealed record DirectQuote(QRow Row, QuotePricing Pricing);

    /// <summary>
    /// Direct deposit offer (LD-060 gap G-C), before the database transaction: the reference quotation (no transaction yet) must be ISSUED, for a
    /// named customer, not expired, on the unit's active price line, and give the same numbers when computed again now (else
    /// SAL_QUOTATION_STALE_PRICE – the sales person issues a new one). The property must still be AVAILABLE.
    /// </summary>
    internal async Task<DirectQuote> PrepareDirectAcceptAsync(long quotationId, CancellationToken ct)
    {
        var q = await LoadAsync(quotationId, SalesPermissions.QuotationAccept, ct);
        if (q.TransactionId is not null)
            throw new BusinessRuleException("SAL_QUOTATION_HAS_TRANSACTION", "Báo giá đã gắn giao dịch – đặt cọc theo giao dịch đó.");
        if (q.Status != "ISSUED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ đặt cọc trực tiếp theo báo giá đã phát hành.");
        if (q.CustomerId is null) throw ValidationException.For("quotationId", "Báo giá tham khảo chưa gắn khách hàng.");
        if (q.ValidUntil < clock.UtcNow) throw new BusinessRuleException("SAL_QUOTATION_EXPIRED", "Báo giá đã hết hạn – lập báo giá mới.");
        if (await pricing.ActivePriceLineIdAsync(q.PropertyId, ct) != q.PriceListLineId)
            throw new BusinessRuleException("SAL_QUOTATION_STALE_PRICE", "Bảng giá của căn đã đổi sau khi phát hành báo giá – lập báo giá mới.");
        var input = JsonSerializer.Deserialize<QuotationInput>(q.InputJson, JsonOptions)!;
        var computed = await ComputeAsync(await ContextAsync(input, forDraft: true, ct), ct);
        if (!SameNumbers(q, computed))
            throw new SalesConflictException("SAL_QUOTATION_STALE_PRICE", "Giá/chính sách đã thay đổi sau khi phát hành báo giá – lập báo giá mới.");
        return new DirectQuote(q, computed.Pricing);
    }

    /// <summary>
    /// In the caller's database transaction, right after the transaction of the direct offer was written: the reference quotation is fixed on it
    /// (ISSUED → ACCEPTED, TransactionId set once – V174), its promotions are reserved (quota re-checked under lock) and pinned, as an issue and an
    /// acceptance on a held transaction would have done.
    /// </summary>
    internal async Task AcceptDirectInTransactionAsync(DirectQuote d, long txId, string channel, long? evidenceDocumentId, CancellationToken ct)
    {
        var q = d.Row;
        var now = clock.UtcNow;
        if (await ExecAsync("""
                UPDATE sal.Quotation SET TransactionId = @txId, Status = 'ACCEPTED', AcceptedAt = @now, AcceptedBy = @UserId, AcceptedChannel = @channel,
                    AcceptanceEvidenceDocumentId = @evidenceDocumentId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @Id AND Status = 'ISSUED' AND TransactionId IS NULL AND RowVersion = @RowVersion;
                """, new { txId, now, me.UserId, channel, evidenceDocumentId, q.Id, q.RowVersion }) == 0)
            throw new ConcurrencyConflictException();
        if (await ExecAsync("""
                UPDATE sal.[Transaction] SET AcceptedQuotationId = @Id, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @txId AND AcceptedQuotationId IS NULL AND Status = 'HOLD';
                """, new { q.Id, txId, me.UserId }) == 0)
            throw new ConflictException("Giao dịch đã thay đổi. Tải lại rồi thử lại.", "SAL_TRANSACTION_STALE");
        await promotions.ReserveAsync(me.TenantId, q.LegalEntityId, q.Id, txId, q.CustomerId!.Value, d.Pricing, q.ValidUntil, me.UserId);
        await promotions.PinAcceptedAsync(q.Id, txId, me.UserId);
        await audit.WriteAsync("ACCEPT", Entity, q.Id, before: new { q.Status, TransactionId = (long?)null },
            after: new { Status = "ACCEPTED", channel, evidenceDocumentId, txId, direct = true }, legalEntityId: q.LegalEntityId, ct: ct);
        await outbox.EnqueueAsync(new QuotationAccepted(me.TenantId, q.LegalEntityId, q.Id, q.QuotationNo, txId, q.PropertyId, q.TotalPrice, now), ct);
    }

    public async Task<QuotationDto> CancelAsync(long id, QuotationActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.QuotationCreate);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var q = await LoadAsync(id, SalesPermissions.QuotationCreate, ct);
        if (q.Status is not ("DRAFT" or "PENDING_APPROVAL" or "ISSUED")) throw new BusinessRuleException("INVALID_TRANSITION", "Báo giá không hủy được ở trạng thái này.");
        await Db.InTransactionAsync(async () =>
        {
            if (q.Status == "PENDING_APPROVAL") await workflow.WithdrawAsync(QuotationWorkflowHandler.Type, id, reason, ct);
            if (await ExecAsync("""
                    UPDATE sal.Quotation SET Status = 'CANCELLED', CancelReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = @Status AND RowVersion = @rv;
                    """, new { id, reason, me.UserId, q.Status, rv }) == 0)
                throw new ConcurrencyConflictException();
            await promotions.ReleaseQuotationAsync(id, $"Hủy báo giá: {reason}", me.UserId);
            await audit.WriteAsync("CANCEL", Entity, id, before: new { q.Status }, after: new { Status = "CANCELLED", reason }, legalEntityId: q.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ payment method change (ADR-090)

    public async Task<SalesRequote> RequoteAsync(long transactionId, long toPlanId, CancellationToken ct = default) =>
        (await RequoteCoreAsync(transactionId, toPlanId, ct)).Requote;

    public async Task<long> ReplaceAcceptedQuotationAsync(long transactionId, long fromQuotationId, long toPlanId, string fingerprint, string changeNo,
        long requestedBy, long approvedBy, string consentChannel, long? evidenceDocumentId, CancellationToken ct = default, bool selfApproved = false)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("The accepted quotation is replaced inside the caller's transaction.");
        if (requestedBy == approvedBy && !selfApproved) throw new AccessDeniedException("WF_SELF_APPROVAL", "Người đề nghị không tự duyệt được.");
        var channel = Input.OneOf(consentChannel, "consentChannel", SalesStatus.AcceptChannels);
        var t = await transactions.LoadAsync(transactionId, null, ct, forUpdate: true);
        if (t.AcceptedQuotationId != fromQuotationId)
            throw new ConflictException("Báo giá được chấp nhận của giao dịch đã thay đổi. Tải lại rồi thử lại.", "SAL_TRANSACTION_STALE");
        if (!SalesStatus.PreContract.Contains(t.Status) && t.Status != "CONTRACT_DRAFTING")
            throw new BusinessRuleException("SAL_TRANSACTION_NOT_ACTIVE", "Hợp đồng đã ký: đổi phương thức thanh toán bằng phụ lục, không thay báo giá.");
        var core = await RequoteCoreAsync(transactionId, toPlanId, ct);
        if (core.Requote.Fingerprint != fingerprint)
            throw new SalesConflictException("SAL_QUOTATION_STALE_PRICE",
                "Kết quả tính lại đã khác lúc đề nghị (giá, chính sách hoặc quy định đã đổi): từ chối đề nghị này rồi lập đề nghị mới.");
        var c = core.Computed;
        var old = core.From;
        var now = clock.UtcNow;
        if (await ExecAsync("""
                UPDATE sal.Quotation SET Status = 'SUPERSEDED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @approvedBy
                WHERE Id = @fromQuotationId AND Status = 'ACCEPTED';
                """, new { fromQuotationId, approvedBy }) == 0)
            throw new ConcurrencyConflictException();
        var no = $"BG{await ScalarAsync<long>("SELECT NEXT VALUE FOR sal.QuotationNo;"):00000000}";
        var id = await ScalarAsync<long>("""
            INSERT INTO sal.Quotation (TenantId, LegalEntityId, QuotationNo, TransactionId, ProjectId, PropertyId, CustomerId, PriceListLineId,
                PaymentPlanTemplateId, PriceExVat, DiscountTotal, DiscountPctOfList, NetPriceExVat, LandValueDeductible, VatAmount, MaintenanceFee, TotalPrice,
                ExpectedSignDate, InputJson, ScheduleJson, CapCheckJson, RuleVersionsJson, CalcEngineVersion, CalculatedAt, ValidUntil, RequiresApproval,
                ApproverRole, Status, CreatedBy, PriceFormulaCode, PriceFormulaVersionId, PriceFormulaVersionNo)
            OUTPUT INSERTED.Id
            VALUES (@TenantId, @LegalEntityId, @no, @TransactionId, @ProjectId, @PropertyId, @CustomerId, @PriceListLineId, @PaymentPlanTemplateId, @PriceExVat,
                @DiscountTotal, @DiscountPctOfList, @NetPriceExVat, @LandValueDeductible, @VatAmount, @MaintenanceFee, @TotalPrice, @ExpectedSignDate,
                @InputJson, @ScheduleJson, @CapCheckJson, @RuleVersionsJson, @CalcEngineVersion, @now, @ValidUntil, @RequiresApproval, @ApproverRole,
                'DRAFT', @requestedBy, @PriceFormulaCode, @PriceFormulaVersionId, @PriceFormulaVersionNo);
            """, Params(c, new { me.TenantId, no, TransactionId = transactionId, core.Ctx.CustomerId, core.Ctx.ExpectedSignDate, requestedBy }));
        await InsertLinesAsync(id, c.Pricing);
        await StorePriceFormulaAsync(id, c, ct);   // ADR-092: the replacement quotation keeps its own snapshot of the formula evaluation
        await ExecAsync("""
            UPDATE sal.Quotation SET Status = 'ISSUED', IssuedBy = @requestedBy, IssuedAt = @now,
                ApprovedBy = CASE WHEN RequiresApproval = 1 THEN @approvedBy END, ApprovedAt = CASE WHEN RequiresApproval = 1 THEN @now END,
                SelfApproved = CASE WHEN RequiresApproval = 1 AND @selfApproved = 1 THEN 1 ELSE 0 END,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @approvedBy
            WHERE Id = @id AND Status = 'DRAFT';
            UPDATE sal.Quotation SET Status = 'ACCEPTED', AcceptedAt = @now, AcceptedBy = @requestedBy, AcceptedChannel = @channel,
                AcceptanceEvidenceDocumentId = @evidenceDocumentId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @approvedBy
            WHERE Id = @id AND Status = 'ISSUED';
            """, new { id, requestedBy, approvedBy, selfApproved, now, channel, evidenceDocumentId });
        if (await ExecAsync("""
                UPDATE sal.[Transaction] SET AcceptedQuotationId = @id, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @approvedBy
                WHERE Id = @transactionId AND AcceptedQuotationId = @fromQuotationId;
                """, new { id, transactionId, fromQuotationId, approvedBy }) == 0)
            throw new ConflictException("Giao dịch đã thay đổi. Tải lại rồi thử lại.", "SAL_TRANSACTION_STALE");
        // Promotions follow the new quotation: the old one gives back its reservations (confirmed ones too – the deal keeps one unit through the new
        // quotation), the new one reserves (quota re-checked), is pinned, and is confirmed again once the deal is past HOLD.
        await promotions.ReleaseReplacedQuotationAsync(fromQuotationId, $"Đổi phương thức thanh toán {changeNo}", approvedBy);
        await promotions.ReserveAsync(me.TenantId, t.LegalEntityId, id, transactionId, t.PrimaryCustomerId, c.Pricing, c.ValidUntil(now), approvedBy);
        await promotions.PinAcceptedAsync(id, transactionId, approvedBy);
        if (t.Status != "HOLD") await promotions.ConfirmTransactionAsync(transactionId, approvedBy);
        await RecordRulesAsync(id, c, ct);
        await audit.WriteAsync("ACCEPT", Entity, id, before: new { replaces = old.QuotationNo, fromPlanId = old.PaymentPlanTemplateId, old.TotalPrice },
            after: new { Status = "ACCEPTED", no, channel, evidenceDocumentId, changeNo, toPlanId, c.Pricing.TotalPrice, requestedBy, approvedBy },
            legalEntityId: t.LegalEntityId, ct: ct);
        await audit.WriteAsync("SUPERSEDE", Entity, fromQuotationId, before: new { Status = "ACCEPTED" }, after: new { Status = "SUPERSEDED", by = no, changeNo },
            legalEntityId: t.LegalEntityId, ct: ct);
        await outbox.EnqueueAsync(new QuotationAccepted(me.TenantId, t.LegalEntityId, id, no, transactionId, t.PropertyId, c.Pricing.TotalPrice, now), ct);
        return id;
    }

    /// <summary>
    /// The repricing of a payment method change (ADR-090 / ADR-092): the quotation calculator and sales-policy evaluation – which apply the new
    /// method's price formula when it names one. Returns the result and the formula evaluation (null when the method has no formula).
    /// </summary>
    internal async Task<(RepriceResult Result, QuotePriceFormula? Formula)> RepriceCoreAsync(RepriceInput input, CancellationToken ct)
    {
        var core = await RequoteCoreAsync(input.TransactionId, input.ToPlanId, ct);
        var from = core.From;
        if (from.Id != input.FromQuotationId || from.PropertyId != input.PropertyId)
            throw new ConflictException("Báo giá được chấp nhận của giao dịch đã thay đổi. Tải lại rồi thử lại.", "SAL_TRANSACTION_STALE");
        if (input.ToPlanVersionNo is { } v && (await methods.GetAsync(input.ToPlanId, ct))?.VersionNo != v)
            throw new SalesConflictException("SAL_PAYMENT_PLAN_NOT_AVAILABLE", "Phương thức thanh toán đã có phiên bản khác: tải lại rồi chọn lại.");
        var r = core.Requote;
        var lines = new List<RepricePriceLine>
        {
            new("PRICE_EX_VAT", "Giá bán chưa VAT (bảng giá)", from.PriceExVat, r.PriceExVat),
            new("DISCOUNT_TOTAL", "Tổng chiết khấu", from.DiscountTotal, r.DiscountTotal),
            new("NET_PRICE_EX_VAT", "Giá sau chiết khấu chưa VAT", from.NetPriceExVat, r.NetPriceExVat),
            new("LAND_VALUE_DEDUCTIBLE", "Giá trị đất được trừ", from.LandValueDeductible, r.LandValueDeductible),
            new("VAT_AMOUNT", "Thuế GTGT", from.VatAmount, r.VatAmount),
            new("MAINTENANCE_FEE", "Phí bảo trì", from.MaintenanceFee, r.MaintenanceFee),
            new("TOTAL_PRICE", "Tổng giá trị", from.TotalPrice, r.TotalPrice),
        };
        var applied = r.Policies.Where(x => x.Result == "APPLIED").Select(x => $"{x.PolicyCode} v{x.VersionNo}").ToList();
        var explanation = $"Tính lại bằng máy tính báo giá hiện hành trên cùng dòng bảng giá #{from.PriceListLineId}, đánh giá lại chính sách bán hàng "
            + $"theo phương thức mới ({(applied.Count == 0 ? "không chính sách nào áp dụng" : "áp dụng: " + string.Join(", ", applied))}); "
            + "không dùng công thức cấu hình riêng.";
        var f = core.Computed.Pricing.PriceFormula;
        if (f is null) return (new RepriceResult(r, lines, explanation, DefaultPaymentMethodRepricer.Code, null, null), null);
        lines.Insert(2, new RepricePriceLine("POLICY_NET_PRICE_EX_VAT", "Giá sau chiết khấu chính sách (trước công thức)", from.NetPriceExVat,
            f.PolicyNetPriceExVat));
        explanation = $"Giá sau chiết khấu chưa VAT tính theo công thức {f.Code} phiên bản {f.VersionNo} của phương thức mới (giá theo chính sách bán hàng "
            + $"trên cùng dòng bảng giá #{from.PriceListLineId}: {f.PolicyNetPriceExVat:#,##0}; theo công thức: {f.Value:#,##0}); "
            + $"thuế GTGT, phí bảo trì và lịch thanh toán tính trên giá theo công thức ({(applied.Count == 0 ? "không chính sách nào áp dụng" : "chính sách áp dụng: " + string.Join(", ", applied))}).";
        return (new RepriceResult(r, lines, explanation, DefaultPaymentMethodRepricer.Code, f.Code, f.VersionNo, null, f.Trace), f);
    }

    /// <summary>
    /// ADR-092: stores the snapshot of the price formula evaluation for the quotation (in the caller's transaction, while it is DRAFT): the engine
    /// runs again with the same inputs; a different version or value (the formula changed meanwhile) is stale.
    /// </summary>
    private async Task StorePriceFormulaAsync(long quotationId, Computed c, CancellationToken ct)
    {
        if (c.Pricing.PriceFormula is not { } f) return;
        var snapshotId = await SnapshotPriceFormulaAsync(f, QuotePriceFormula.SourceQuotation, quotationId, ct);
        await ExecAsync("UPDATE sal.Quotation SET PriceFormulaSnapshotId = @snapshotId WHERE Id = @quotationId AND Status = 'DRAFT';",
            new { snapshotId, quotationId });
    }

    internal async Task<long> SnapshotPriceFormulaAsync(QuotePriceFormula f, string sourceType, long sourceId, CancellationToken ct)
    {
        var r = await formulas.EvaluateAsync(f.Request(sourceType, sourceId), ct);
        if (r.VersionId != f.VersionId || r.Value is not decimal v || v != f.Value || r.SnapshotId is not { } snapshotId)
            throw new SalesConflictException("SAL_QUOTATION_STALE_PRICE",
                $"Công thức giá {f.Code} vừa đổi phiên bản hoặc kết quả trong lúc lưu: tính lại rồi thử lại.");
        return snapshotId;
    }

    private sealed record RequoteCore(SalesRequote Requote, Computed Computed, Ctx Ctx, QRow From);

    private async Task<RequoteCore> RequoteCoreAsync(long transactionId, long toPlanId, CancellationToken ct)
    {
        var t = await transactions.LoadAsync(transactionId, null, ct);
        var fromId = t.AcceptedQuotationId ?? throw new BusinessRuleException("SAL_NO_ACCEPTED_QUOTATION", "Giao dịch chưa có báo giá được chấp nhận.");
        var from = await FirstAsync<QRow>($"{Select} WHERE Id = @fromId AND IsDeleted = 0;", new { fromId })
                   ?? throw new NotFoundException("Báo giá", fromId);
        if (from.PaymentPlanTemplateId == toPlanId) throw ValidationException.For("toPlanId", "Trùng phương thức thanh toán hiện tại.");
        var input = JsonSerializer.Deserialize<QuotationInput>(from.InputJson, JsonOptions)!;
        var today = clock.BusinessToday;
        // The expected signing date of the accepted quotation; once it has passed, today (the contract is not signed yet or is signed already –
        // the contract module schedules a signed contract from its own signing date).
        DateOnly? expected = from.ExpectedSignDate is { } e && e < today ? today : from.ExpectedSignDate;
        var ctx = await ContextAsync(new QuotationInput(null, toPlanId, null, transactionId, expected, input.ManualValues), forDraft: true, ct, forChange: true);
        if (await pricing.ActivePriceLineIdAsync(from.PropertyId, ct) != from.PriceListLineId)
            throw new SalesConflictException("SAL_QUOTATION_STALE_PRICE",
                "Bảng giá của căn đã đổi sau khi khách chấp nhận báo giá: không tính lại được trên cùng cơ sở giá.");
        var c = await ComputeAsync(ctx, ct);
        if (c.Pricing.PriceListLineId != from.PriceListLineId)
            throw new SalesConflictException("SAL_QUOTATION_STALE_PRICE", "Bảng giá của căn đã đổi: không tính lại được trên cùng cơ sở giá.");
        var p = c.Pricing;
        var schedule = p.Schedule.Select(s => new SalesRequoteInstallment(s.SeqNo, s.LineName, s.TriggerType, s.Component, s.PrincipalExVat, s.Vat,
            s.AmountDue, s.DueDate, s.DueTermText)).ToList();
        var policies = p.Policies.Select(l => new SalesRequotePolicy(l.PolicyCode, l.VersionNo, l.PolicyName, l.Effect, l.Result,
            l.Result == "APPLIED" ? l.Amount : 0m, l.Detail)).ToList();
        var requote = new SalesRequote(t.Id, t.TransactionNo, t.Status, from.Id, from.QuotationNo, from.PaymentPlanTemplateId, from.TotalPrice,
            from.ScheduleJson, toPlanId, p.PriceExVat, p.DiscountTotal, p.NetPriceExVat, p.LandValueDeductible, p.VatAmount, p.MaintenanceFee, p.TotalPrice,
            schedule, policies, c.Decision.RequiresApproval, c.Decision.ApproverRole, Fingerprint(c), from.AcceptedChannel)
        {
            PriceFormula = p.PriceFormula is { } f ? new SalesPriceFormula(f.Code, f.VersionId, f.VersionNo, f.Value, f.PolicyNetPriceExVat, f.Trace) : null,
        };
        return new RequoteCore(requote, c, ctx, from);
    }

    /// <summary>What approval must find again: amounts of the price and of every installment, rule / policy / plan versions, the discount tier.
    /// Due dates are left out – they follow the day of approval.</summary>
    private static string Fingerprint(Computed c)
    {
        var p = c.Pricing;
        var text = JsonSerializer.Serialize(new
        {
            p.PriceListLineId, p.PriceExVat, p.DiscountTotal, p.NetPriceExVat, p.LandValueDeductible, p.VatAmount, p.MaintenanceFee, p.TotalPrice,
            schedule = p.Schedule.Select(s => new { s.SeqNo, s.Component, s.TriggerType, s.PrincipalExVat, s.Vat, s.AmountDue }),
            rules = RuleVersionsJson(c), c.Decision.RequiresApproval, c.Decision.ApproverRole,
        }, JsonOptions);
        // ADR-092: the formula version and its result (absent without a formula, so fingerprints of earlier requests stay the same).
        if (p.PriceFormula is { } f) text += $"|formula:{f.Code}:{f.VersionId}:{f.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
    }

    // ------------------------------------------------------------------------------------------------------------------ helpers

    private sealed record Ctx(QuotePricingRequest Request, long? TransactionId, long? CustomerId, long? SalesUserId, DateOnly? ExpectedSignDate,
        DateOnly Today, string InputJson);

    private sealed record Computed(QuotePricing Pricing, DiscountDecision Decision, int ValidityHours, ResolvedRule DiscountRule, ResolvedRule ValidityRule,
        string InputJson)
    {
        public DateTime ValidUntil(DateTime now) => now.AddHours(ValidityHours);
    }

    /// <summary>
    /// Who and what the quotation is for. With a transaction: it must be open (before the contract) and owned by the caller (or the caller may
    /// release others' holds – a team lead), property and customer are those of the transaction. Without one: a reference quotation on an
    /// AVAILABLE property (03 §2.4 step 1), the customer optional.
    /// </summary>
    private async Task<Ctx> ContextAsync(QuotationInput r, bool forDraft, CancellationToken ct, bool forChange = false)
    {
        var planId = r.PaymentPlanTemplateId ?? throw ValidationException.For("paymentPlanTemplateId", "Bắt buộc.");
        var manual = Input.ManualValues(r.ManualValues);
        var today = clock.BusinessToday;
        if (!forChange && r.ExpectedSignDate is { } sd && (sd < today || sd > today.AddYears(2)))
            throw ValidationException.For("expectedSignDate", "Ngày ký dự kiến từ hôm nay đến tối đa 2 năm.");
        long propertyId;
        long? customerId = r.CustomerId, salesUserId = null;
        string channel = "DIRECT";
        long? agencyPartnerId = null;
        long legalEntityId;
        if (r.TransactionId is { } txId)
        {
            // A payment method change (ADR-090) is checked by M11 (its own permission and project scope) and also runs once the contract exists.
            var t = await transactions.LoadAsync(txId, forChange ? null : SalesPermissions.QuotationCreate, ct);
            if (!SalesStatus.PreContract.Contains(t.Status) && !(forChange && t.Status is "CONTRACT_DRAFTING" or "CONTRACT_SIGNED"))
                throw new BusinessRuleException("SAL_TRANSACTION_NOT_ACTIVE", "Giao dịch không còn ở giai đoạn giữ chỗ / đặt cọc.");
            if (!forChange && t.SalesUserId != me.UserId && !permissions.Has(SalesPermissions.HoldRelease))
                throw new AccessDeniedException("SAL_NOT_TRANSACTION_OWNER", "Chỉ Sale phụ trách giao dịch (hoặc trưởng nhóm) lập báo giá cho giao dịch.");
            if (r.PropertyId is { } rp && rp != t.PropertyId) throw ValidationException.For("propertyId", "Không khớp với sản phẩm của giao dịch.");
            if (customerId is { } rc && rc != t.PrimaryCustomerId) throw ValidationException.For("customerId", "Không khớp với khách hàng của giao dịch.");
            propertyId = t.PropertyId;
            customerId = t.PrimaryCustomerId;
            salesUserId = t.SalesUserId;
            channel = t.SalesChannel;
            agencyPartnerId = t.AgencyPartnerId;
            legalEntityId = t.LegalEntityId;
        }
        else
        {
            propertyId = r.PropertyId ?? throw ValidationException.For("propertyId", "Bắt buộc khi không gắn giao dịch.");
            var p = await properties.GetAsync(propertyId, ct);
            if (p is null || !(await access.ForPermissionAsync(SalesPermissions.QuotationCreate, ct)).Allows(p.ProjectId))
                throw new NotFoundException("Sản phẩm", propertyId);
            if (forDraft && p.SalesStatus != "AVAILABLE")
                throw new SalesConflictException("SAL_PROPERTY_NOT_AVAILABLE", "Báo giá tham khảo chỉ cho sản phẩm đang mở bán; căn đã có giao dịch thì báo giá theo giao dịch.");
            legalEntityId = p.LegalEntityId;
        }
        var facts = new Dictionary<string, object?>(StringComparer.Ordinal) { ["channel"] = channel };
        if (customerId is { } cid)
        {
            var c = await transactions.CustomerAsync(cid, legalEntityId, ct);
            facts["customer.type"] = c.CustomerType;
            facts["customer.segment"] = c.SegmentCode;
            facts["customer.isForeigner"] = c.IsForeigner;
        }
        var info = await properties.GetAsync(propertyId, ct) ?? throw new NotFoundException("Sản phẩm", propertyId);
        await promotionFacts.AddAsync(facts, info.ProjectId, customerId, r.TransactionId, agencyPartnerId, extraUnits: r.TransactionId is null ? 1 : 0, ct);
        var usage = await promotions.UsageAsync(info.ProjectId, customerId, r.TransactionId);
        var input = JsonSerializer.Serialize(new QuotationInput(propertyId, planId, customerId, r.TransactionId, r.ExpectedSignDate,
            manual is null ? null : new Dictionary<string, decimal>(manual)), JsonOptions);
        return new Ctx(new QuotePricingRequest(propertyId, planId, today, r.ExpectedSignDate, facts, manual, usage) { TransactionId = r.TransactionId }, r.TransactionId, customerId, salesUserId,
            r.ExpectedSignDate, today, input);
    }

    private async Task<Computed> ComputeAsync(Ctx ctx, CancellationToken ct)
    {
        var priced = await pricing.PriceAsync(ctx.Request, ct);
        if (!priced.CapsPassed)
            throw new BusinessRuleException("COL_CAP_EXCEEDED", "Lịch thanh toán vượt trần thu tiền (COL_PAYMENT_CAPS).",
                new Dictionary<string, string[]> { ["caps"] = priced.Caps.Where(c => !c.Passed).Select(c => c.Code).ToArray() });
        var scope = new RuleScope(priced.LegalEntityId, priced.ProjectId);
        var discountRule = await rules.RequireAsync(SalesRules.DiscountApproval, scope, ctx.Today, ct);
        var decision = Decide(SalesPolicies.ParseDiscount(discountRule.ValueJson), priced);
        if (decision.ExceedsLimit)
            throw new BusinessRuleException("SAL_DISCOUNT_EXCEEDS_LIMIT", $"Chiết khấu {priced.DiscountPctOfList:0.##}% vượt bậc cao nhất được phép duyệt.");
        var validityRule = await rules.RequireAsync(SalesRules.QuotationPolicy, scope, ctx.Today, ct);
        return new Computed(priced, decision, SalesPolicies.ParseQuotationValidityHours(validityRule.ValueJson), discountRule, validityRule, ctx.InputJson);
    }

    /// <summary>SAL.DISCOUNT.APPLY inputs (LD-060 catalogue): discount % / amount on the list price, list price ex VAT, applied policy codes.</summary>
    private async Task<RuleDecision> EvaluateDiscountRulesAsync(QRow q, QuotePricing p, CancellationToken ct)
    {
        var unit = await ruleGate.UnitAsync(p.LegalEntityId, p.ProjectId, p.PropertyId, ct);
        var applied = p.Policies.Where(x => x.Result == "APPLIED").Select(x => x.PolicyCode).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        return await ruleGate.EvaluateAsync(SalesRuleGate.DiscountApply, unit, new()
        {
            ["DISCOUNT_PCT"] = Math.Round(p.DiscountPctOfList, 4, MidpointRounding.AwayFromZero), ["DISCOUNT_AMOUNT"] = p.DiscountTotal,
            ["PRICE"] = p.PriceExVat,
            // several applied policies: their codes joined by "," (a condition tests one with IN / a comparison on a single policy)
            ["POLICY_CODE"] = applied.Count == 0 ? null : string.Join(",", applied),
        }, Entity, q.Id, ct);
    }

    /// <summary>
    /// A REQUIRE_APPROVAL of the rule engine (configured or fail-closed) on top of the core tier: never less than the core decision. The rule's
    /// workflowCode is taken as the approval level when it is one (SALES_MANAGER … BOARD = variants of QUOTATION_DISCOUNT), else the lowest
    /// level. The stored RequiresApproval column keeps the core tier (the stale check compares it); the effective level goes to ApproverRole.
    /// </summary>
    internal static DiscountDecision ApplyRules(DiscountDecision core, RuleDecision rules)
    {
        if (!SalesRuleGate.RequiresApproval(rules)) return core;
        var level = rules.Action.WorkflowCode is { } w && SalesPolicies.ApprovalLevels.Contains(w) ? w : SalesPolicies.ApprovalLevels[0];
        return SalesPolicies.RequireAtLeast(core, level);
    }

    /// <summary>SAL_DISCOUNT_APPROVAL tier, raised to the PROP_PROMOTION_STACKING level when the promotions exceed its maximum (ADR-083).</summary>
    private static DiscountDecision Decide(DiscountApproval approval, QuotePricing priced)
    {
        // ADR-094 (BQ-199): without the discount due to the payment method's price formula, unless the business counts it.
        var d = approval.Decide(priced.ApprovalDiscountPctOfList ?? priced.DiscountPctOfList, priced.HasManualDiscount);
        return priced.ExceedsMaxTotal ? SalesPolicies.RequireAtLeast(d, priced.ExceedApproverRole) : d;
    }

    private object Params(Computed c, object extra)
    {
        var p = c.Pricing;
        var values = new Dictionary<string, object?>
        {
            ["LegalEntityId"] = p.LegalEntityId, ["ProjectId"] = p.ProjectId, ["PropertyId"] = p.PropertyId, ["PriceListLineId"] = p.PriceListLineId,
            ["PaymentPlanTemplateId"] = p.PaymentPlanTemplateId, ["PriceExVat"] = p.PriceExVat, ["DiscountTotal"] = p.DiscountTotal,
            ["DiscountPctOfList"] = Math.Round(p.DiscountPctOfList, 4, MidpointRounding.AwayFromZero), ["NetPriceExVat"] = p.NetPriceExVat,
            ["LandValueDeductible"] = p.LandValueDeductible, ["VatAmount"] = p.VatAmount, ["MaintenanceFee"] = p.MaintenanceFee, ["TotalPrice"] = p.TotalPrice,
            ["InputJson"] = c.InputJson, ["ScheduleJson"] = JsonSerializer.Serialize(p.Schedule, JsonOptions),
            ["CapCheckJson"] = JsonSerializer.Serialize(new { basis = p.CapBasis, basisAmount = p.CapBasisAmount, limits = p.Caps }, JsonOptions),
            ["RuleVersionsJson"] = RuleVersionsJson(c), ["CalcEngineVersion"] = p.CalcEngineVersion, ["now"] = clock.UtcNow,
            ["ValidUntil"] = c.ValidUntil(clock.UtcNow), ["RequiresApproval"] = c.Decision.RequiresApproval, ["ApproverRole"] = c.Decision.ApproverRole,
            ["PriceFormulaCode"] = p.PriceFormula?.Code, ["PriceFormulaVersionId"] = p.PriceFormula?.VersionId, ["PriceFormulaVersionNo"] = p.PriceFormula?.VersionNo,
        };
        foreach (var prop in extra.GetType().GetProperties()) values[prop.Name] = prop.GetValue(extra);
        return new Dapper.DynamicParameters(values);
    }

    private static string RuleVersionsJson(Computed c) => JsonSerializer.Serialize(new
    {
        rules = c.Pricing.Rules.Append(new QuoteRuleVersion(c.DiscountRule.RuleCode, c.DiscountRule.VersionId, c.DiscountRule.VersionNo))
            .Append(new QuoteRuleVersion(c.ValidityRule.RuleCode, c.ValidityRule.VersionId, c.ValidityRule.VersionNo)),
        policies = c.Pricing.Policies.Where(x => x.Result == "APPLIED").Select(x => new { id = x.PolicyId, code = x.PolicyCode, versionNo = x.VersionNo }),
        paymentPlan = new { id = c.Pricing.PaymentPlanTemplateId, code = c.Pricing.PlanCode, versionNo = c.Pricing.PlanVersionNo },
        priceListLineId = c.Pricing.PriceListLineId,
    }, JsonOptions);

    private static bool SameNumbers(QRow q, Computed c)
    {
        var p = c.Pricing;
        return q.PriceListLineId == p.PriceListLineId && q.PriceExVat == p.PriceExVat && q.DiscountTotal == p.DiscountTotal && q.NetPriceExVat == p.NetPriceExVat
               && q.VatAmount == p.VatAmount && q.MaintenanceFee == p.MaintenanceFee && q.TotalPrice == p.TotalPrice
               && q.LandValueDeductible == p.LandValueDeductible && q.RequiresApproval == c.Decision.RequiresApproval
               && q.ScheduleJson == JsonSerializer.Serialize(p.Schedule, JsonOptions) && q.RuleVersionsJson == RuleVersionsJson(c)
               && q.PriceFormulaCode == p.PriceFormula?.Code && q.PriceFormulaVersionId == p.PriceFormula?.VersionId;
    }

    private async Task InsertLinesAsync(long quotationId, QuotePricing p)
    {
        foreach (var l in p.Policies)
            await ExecAsync("""
                INSERT INTO sal.QuotationPolicyLine (TenantId, QuotationId, SalesPolicyId, PolicyCode, PolicyVersionNo, ApplyOrder, Effect, Result, BaseAmount,
                    Amount, Capped, Manual, Description, Detail, StackGroup, BenefitKind, BenefitJson, InstallmentSeqNo, DisplaySeqNo,
                    IsConditional, ConditionNote, CreatedBy)
                VALUES (@TenantId, @quotationId, @PolicyId, @PolicyCode, @VersionNo, @ApplyOrder, @Effect, @Result, @BaseAmount, @Amount, @Capped, @Manual,
                    @Description, @Detail, @StackGroup, @BenefitKind, @BenefitJson, @InstallmentSeqNo, @DisplaySeqNo, @IsConditional,
                    @ConditionNote, @UserId);
                """, new
            {
                me.TenantId, quotationId, l.PolicyId, l.PolicyCode, l.VersionNo, ApplyOrder = (short)l.ApplyOrder, l.Effect, l.Result, l.BaseAmount,
                Amount = l.Result == "APPLIED" ? l.Amount : 0m, l.Capped, l.Manual,
                Description = l.PolicyName.Length > 500 ? l.PolicyName[..500] : l.PolicyName,
                Detail = l.Detail is { Length: > 1000 } dt ? dt[..1000] : l.Detail, l.StackGroup, BenefitKind = l.Benefit?.Kind,
                BenefitJson = l.Benefit is null ? null : PromotionLedger.BenefitJson(l.Benefit), l.InstallmentSeqNo,
                DisplaySeqNo = l.Result == "APPLIED" ? l.DisplaySeqNo : null, IsConditional = l.Result == "APPLIED" && l.Conditional,
                ConditionNote = l.Result == "APPLIED" && l.Conditional ? l.ConditionNote : null, me.UserId,
            });
    }

    private async Task RecordRulesAsync(long id, Computed c, CancellationToken ct)
    {
        var context = JsonSerializer.Serialize(new { c.Pricing.PropertyId, c.Pricing.DiscountPctOfList, c.Pricing.HasManualDiscount });
        await rules.RecordEvaluationAsync(c.DiscountRule, Entity, id, context,
            JsonSerializer.Serialize(new { c.Decision.RequiresApproval, c.Decision.ApproverRole }), ct);
        await rules.RecordEvaluationAsync(c.ValidityRule, Entity, id, context, JsonSerializer.Serialize(new { c.ValidityHours }), ct);
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal const string Select = """
        SELECT Id, QuotationNo, LegalEntityId, TransactionId, ProjectId, PropertyId, CustomerId, PriceListLineId, PaymentPlanTemplateId, PriceExVat, DiscountTotal,
               DiscountPctOfList, NetPriceExVat, LandValueDeductible, VatAmount, MaintenanceFee, TotalPrice, ExpectedSignDate, InputJson, ScheduleJson,
               CapCheckJson, RuleVersionsJson, CalcEngineVersion, CalculatedAt, ValidUntil, RequiresApproval, ApproverRole, IssuedBy, IssuedAt, ApprovedBy,
               ApprovedAt, AcceptedAt, AcceptedBy, AcceptedChannel, AcceptanceEvidenceDocumentId, CancelReason, Status, CreatedBy, CreatedAt, RowVersion,
               PriceFormulaCode, PriceFormulaVersionId, PriceFormulaVersionNo, PriceFormulaSnapshotId
        FROM sal.Quotation
        """;

    internal async Task<QRow> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var q = await FirstAsync<QRow>($"{Select} WHERE Id = @id AND IsDeleted = 0;", new { id });
        if (q is null || !(await access.ForPermissionAsync(permission, ct)).Allows(q.ProjectId)) throw new NotFoundException("Báo giá", id);
        return q;
    }

    private sealed record LineRow(long SalesPolicyId, string PolicyCode, int PolicyVersionNo, int ApplyOrder, string Effect, string Result,
        decimal? BaseAmount, decimal Amount, bool Capped, bool Manual, string Description, string? Detail, string? StackGroup, string? BenefitKind,
        string? BenefitJson, short? InstallmentSeqNo, short? DisplaySeqNo, bool IsConditional, string? ConditionNote)
    {
        public QuotationPolicyLineDto ToDto()
        {
            JsonElement? benefit = null;
            if (BenefitJson is { Length: > 0 } b)
            {
                using var d = JsonDocument.Parse(b);
                benefit = d.RootElement.Clone();
            }
            return new QuotationPolicyLineDto(SalesPolicyId, PolicyCode, PolicyVersionNo, ApplyOrder, Effect, Result, BaseAmount, Amount, Capped, Manual,
                Description, Detail, StackGroup, BenefitKind, benefit, InstallmentSeqNo, DisplaySeqNo, IsConditional, ConditionNote);
        }
    }

    internal sealed record QRow(long Id, string QuotationNo, long LegalEntityId, long? TransactionId, long ProjectId, long PropertyId, long? CustomerId,
        long PriceListLineId, long PaymentPlanTemplateId, decimal PriceExVat, decimal DiscountTotal, decimal DiscountPctOfList, decimal NetPriceExVat,
        decimal LandValueDeductible, decimal VatAmount, decimal MaintenanceFee, decimal TotalPrice, DateOnly? ExpectedSignDate, string InputJson,
        string ScheduleJson, string CapCheckJson, string RuleVersionsJson, string CalcEngineVersion, DateTime CalculatedAt, DateTime ValidUntil,
        bool RequiresApproval, string? ApproverRole, long? IssuedBy, DateTime? IssuedAt, long? ApprovedBy, DateTime? ApprovedAt, DateTime? AcceptedAt,
        long? AcceptedBy, string? AcceptedChannel, long? AcceptanceEvidenceDocumentId, string? CancelReason, string Status, long? CreatedBy,
        DateTime CreatedAt, byte[] RowVersion, string? PriceFormulaCode, long? PriceFormulaVersionId, int? PriceFormulaVersionNo, long? PriceFormulaSnapshotId)
    {
        public QuotationDto ToDto(string? propertyCode, string? customerName, IReadOnlyList<QuotationPolicyLineDto> lines, DateTime now) => new(Id, QuotationNo,
            LegalEntityId, TransactionId, ProjectId, PropertyId, propertyCode, CustomerId, customerName, PriceListLineId, PaymentPlanTemplateId, PriceExVat,
            DiscountTotal, DiscountPctOfList, NetPriceExVat, LandValueDeductible, VatAmount, MaintenanceFee, TotalPrice, ExpectedSignDate, Json(InputJson),
            Json(ScheduleJson), Json(CapCheckJson), Json(RuleVersionsJson), CalcEngineVersion, CalculatedAt, ValidUntil,
            Status is "DRAFT" or "PENDING_APPROVAL" or "ISSUED" && ValidUntil < now, RequiresApproval, ApproverRole, IssuedBy, IssuedAt, ApprovedBy,
            ApprovedAt, AcceptedAt, AcceptedBy, AcceptedChannel, AcceptanceEvidenceDocumentId, CancelReason, Status, CreatedBy, CreatedAt, lines,
            Convert.ToBase64String(RowVersion));

        private static JsonElement Json(string s)
        {
            using var d = JsonDocument.Parse(s);
            return d.RootElement.Clone();
        }
    }
}

/// <summary>Default <see cref="IPaymentMethodRepricer"/> (ADR-090): exactly the quotation calculator and policy evaluation. Replaceable (ADR-091).</summary>
internal sealed class DefaultPaymentMethodRepricer(QuotationService quotations) : IPaymentMethodRepricer
{
    public const string Code = "SALES_QUOTATION_DEFAULT";

    public async Task<RepriceResult> RepriceAsync(RepriceInput input, CancellationToken ct = default) => (await quotations.RepriceCoreAsync(input, ct)).Result;
}

/// <summary>
/// The registered <see cref="IPaymentMethodRepricer"/> (ADR-092): when the new payment method names a price formula (group
/// PRICE_BY_PAYMENT_METHOD), the price after discount comes from that formula – the same calculation as a new quotation with that method, so the
/// preview, the request and the replacement quotation agree – and the result carries the formula code, version and (for a source document) the
/// evaluation snapshot. Without a formula it is exactly the default (<see cref="DefaultPaymentMethodRepricer"/>). A formula error is the engine's
/// error; there is no fall back to the policy price.
/// </summary>
internal sealed class FormulaPaymentMethodRepricer(QuotationService quotations) : IPaymentMethodRepricer
{
    public const string Code = "PRICE_FORMULA_BY_PAYMENT_METHOD";

    public async Task<RepriceResult> RepriceAsync(RepriceInput input, CancellationToken ct = default)
    {
        var (result, formula) = await quotations.RepriceCoreAsync(input, ct);
        if (formula is null) return result;
        long? snapshotId = input is { SourceType: { Length: > 0 } st, SourceId: { } sid }
            ? await quotations.SnapshotPriceFormulaAsync(formula, st, sid, ct)
            : null;
        return result with { RepricerCode = Code, FormulaSnapshotId = snapshotId };
    }
}
