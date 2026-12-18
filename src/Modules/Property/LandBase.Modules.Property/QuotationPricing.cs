using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Property;

/// <summary>
/// The quotation calculator of 03 §2.4, owned by M06 because every input is M06 data (price line, policies, payment plan template):
///  1. the line of the ACTIVE price-list version (PriceExVat, LandValueDeductible);
///  2–5. facts (property + plan + the caller's customer/channel facts), approved policies effective on the quote date, evaluated by
///       <see cref="PolicyEvaluator"/> (same code as the M06 preview) → DiscountTotal, NetPriceExVat;
///  6–8. VAT and maintenance fund on the net price with <see cref="PriceCalculator"/>: the land value deductible stays the one of the price line
///       (a discount does not reduce it – ⚠BQ-20, capped at the net price), the fund is on the price after discount (⚠BQ-21);
///  9. schedule of the APPROVED payment plan template effective on the quote date and the COL_PAYMENT_CAPS check.
/// Pure reads – nothing is written; the caller stores the result and the rule versions used.
/// </summary>
internal sealed class QuotationPricing(IDbSession db, IProjectDirectory projects, IBusinessRules rules) : RepositoryBase(db), IQuotationPricing,
    IPropertySalesDirectory, IPropertyCounters
{
    public const string EngineVersion = "Q1.0";

    public async Task<long?> ActivePriceLineIdAsync(long propertyId, CancellationToken ct = default) =>
        (await ActiveLineAsync(propertyId))?.Id;

    public async Task<QuotePricing> PriceAsync(QuotePricingRequest r, CancellationToken ct = default)
    {
        var p = await FirstAsync<PropRow>("""
            SELECT p.Id, p.LegalEntityId, p.ProjectId, p.SubdivisionId, p.PropertyTypeId, p.FloorNo, p.Direction, p.PriceAreaBasis, p.NetAreaM2,
                   p.GrossAreaM2, p.LandAreaM2, p.FloorAreaM2, t.TypeCode, t.Category
            FROM prop.Property p JOIN prop.PropertyType t ON t.Id = p.PropertyTypeId WHERE p.Id = @PropertyId AND p.IsDeleted = 0;
            """, new { r.PropertyId }) ?? throw new NotFoundException("Sản phẩm", r.PropertyId);
        var line = await ActiveLineAsync(p.Id)
                   ?? throw new BusinessRuleException("PROP_PRICE_NOT_ACTIVE", "Căn chưa có giá trong bảng giá đang hiệu lực.");
        var plan = await FirstAsync<PlanRow>("""
            SELECT Id, ProjectId, PlanCode, PlanType, VersionNo, EffectiveFrom, EffectiveTo, Status FROM prop.PaymentPlanTemplate
            WHERE Id = @PaymentPlanTemplateId AND IsDeleted = 0;
            """, new { r.PaymentPlanTemplateId });
        if (plan is null || plan.ProjectId != p.ProjectId || plan.Status != "APPROVED" || plan.EffectiveFrom > r.QuoteDate
            || (plan.EffectiveTo is { } to && to < r.QuoteDate))
            throw new BusinessRuleException("SAL_PAYMENT_PLAN_NOT_AVAILABLE",
                "Mẫu lịch thanh toán không thuộc dự án, chưa được duyệt hoặc không hiệu lực vào ngày báo giá.");

        // Facts (03 §5.2): property facts from the property, plan facts from the template, the rest from the caller.
        var facts = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (k, v) in r.Facts)
        {
            if (k.StartsWith("property.", StringComparison.Ordinal) || k.StartsWith("plan.", StringComparison.Ordinal) || k is "date.quote" or "quotation.hasPolicy")
                throw new InvalidOperationException($"Fact {k} is computed by the calculator.");
            if (!SalesPolicyDsl.Facts.ContainsKey(k)) throw new InvalidOperationException($"Unknown fact {k}.");
            facts[k] = v;
        }
        var priced = new PricedProperty(p.Id, p.PropertyTypeId, p.PriceAreaBasis, p.NetAreaM2, p.GrossAreaM2, p.LandAreaM2, p.FloorAreaM2);
        facts["property.typeCode"] = p.TypeCode;
        facts["property.typeCategory"] = p.Category;
        facts["property.floorNo"] = p.FloorNo;
        facts["property.direction"] = p.Direction;
        facts["property.netAreaM2"] = p.NetAreaM2;
        facts["property.grossAreaM2"] = p.GrossAreaM2;
        facts["property.landAreaM2"] = p.LandAreaM2;
        facts["property.areaM2"] = PriceCalculator.AreaOf(priced);
        var path = new List<string>();
        for (long? sid = p.SubdivisionId; sid is { } s && path.Count < 10;)
        {
            var sub = await projects.GetSubdivisionAsync(s, ct);
            if (sub is null) break;
            path.Insert(0, sub.SubdivisionCode);
            sid = sub.ParentSubdivisionId;
        }
        facts["property.subdivisionCode"] = path.LastOrDefault();
        facts["property.subdivisionPath"] = path.ToArray();
        facts["property.listPriceExVat"] = line.PriceExVat;
        facts["plan.type"] = plan.PlanType;
        facts["plan.code"] = plan.PlanCode;
        facts["date.quote"] = r.QuoteDate;
        if (r.ExpectedSignDate is { } sign) facts["date.sign"] = sign;

        var used = new List<ResolvedRule>();
        async Task<ResolvedRule> Rule(string code, RuleScope scope)
        {
            var rule = await rules.RequireAsync(code, scope, r.QuoteDate, ct);
            if (used.All(u => u.VersionId != rule.VersionId)) used.Add(rule);
            return rule;
        }
        var rounding = PriceCalculator.ParseRounding((await Rule(RulePricer.RoundingRuleCode, new RuleScope(p.LegalEntityId))).ValueJson);
        var typeScope = new RuleScope(p.LegalEntityId, p.ProjectId, p.PropertyTypeId);
        var vat = PriceCalculator.ParseVat((await Rule(RulePricer.VatRuleCode, typeScope)).ValueJson);
        var fund = PriceCalculator.ParseMaintenance((await Rule(RulePricer.MaintenanceRuleCode, typeScope)).ValueJson);
        var caps = PaymentScheduleCalculator.ParseCaps((await Rule(PaymentPlanService.CapsRuleCode, new RuleScope(p.LegalEntityId, p.ProjectId))).ValueJson);

        var policyRows = (await QueryAsync<PolicyRow>("""
            SELECT Id, PolicyCode, PolicyName, VersionNo, EffectiveFrom, EffectiveTo, Priority, Stackable, StackGroup, ConditionJson, CalculationJson, MaxValuePct
            FROM prop.SalesPolicy
            WHERE ProjectId = @ProjectId AND IsDeleted = 0 AND Status = 'APPROVED' AND EffectiveFrom <= @QuoteDate
              AND (EffectiveTo IS NULL OR EffectiveTo >= @QuoteDate);
            """, new { p.ProjectId, r.QuoteDate })).GroupBy(x => x.PolicyCode).Select(g => g.MaxBy(x => x.VersionNo)!).ToList();
        var candidates = policyRows.Select(x => new PolicyCandidate(x.Id, x.PolicyCode, x.VersionNo, x.Priority, x.Stackable, x.StackGroup,
            x.EffectiveFrom, x.EffectiveTo, SalesPolicyDsl.ParseCondition(x.ConditionJson), SalesPolicyDsl.ParseCalculation(x.CalculationJson),
            x.MaxValuePct)).ToList();
        var evaluation = PolicyEvaluator.Evaluate(candidates, new PolicyEvaluationInput(line.PriceExVat, r.QuoteDate, facts, r.ManualValues, rounding));
        facts["quotation.hasPolicy"] = evaluation.Applied.Select(a => a.PolicyCode).ToArray();
        if (evaluation.NetPriceExVat <= 0)
            throw new BusinessRuleException("SAL_DISCOUNT_EXCEEDS_LIMIT", "Chiết khấu làm giá sau chiết khấu bằng 0.");

        var land = vat.LandDeductionMethod == PriceCalculator.LandDeductionNone ? 0m : Math.Min(line.LandValueDeductible, evaluation.NetPriceExVat);
        var price = PriceCalculator.Calculate(new PriceLineInput(p.Id, null, evaluation.NetPriceExVat, land, null, null), priced, vat, fund, rounding);

        var planLines = (await QueryAsync<PlanLine>("""
            SELECT SeqNo, LineName, TriggerType, DaysOffset, FixedDate, MilestoneCode, BasisType, Pct, Amount, Component, GraceDays
            FROM prop.PaymentPlanTemplateLine WHERE TemplateId = @Id ORDER BY SeqNo;
            """, new { plan.Id })).ToList();
        PaymentScheduleCalculator.Validate(planLines);
        var items = PaymentScheduleCalculator.Generate(planLines, price.PriceExVat, price.VatAmount, price.MaintenanceFee, 0m, r.ExpectedSignDate, rounding);
        var check = PaymentScheduleCalculator.CheckCaps(items, caps, price.PriceExVat, price.VatAmount, 0m);

        var names = policyRows.ToDictionary(x => x.Id, x => x.PolicyName);
        return new QuotePricing(p.Id, p.ProjectId, p.LegalEntityId, line.Id, line.PriceListVersionId, plan.Id, plan.PlanCode, plan.PlanType, plan.VersionNo,
            line.PriceExVat, evaluation.DiscountTotal, evaluation.DiscountPctOfList, evaluation.HasManualDiscount, price.PriceExVat, price.LandValueDeductible,
            price.VatAmount, price.MaintenanceFee, price.TotalPrice,
            evaluation.Lines.Select(l => new QuotePolicyLine(l.PolicyId, l.PolicyCode, names.GetValueOrDefault(l.PolicyId, l.PolicyCode), l.VersionNo,
                l.ApplyOrder, l.Effect, l.Result, l.BaseAmount, l.Amount, l.Capped, l.Manual)).ToList(),
            items.Select(i => new QuoteInstallment(i.SeqNo, i.LineName, i.TriggerType, i.Component, i.MilestoneCode, i.PrincipalExVat, i.Vat, i.AmountDue,
                i.DueDate)).ToList(),
            check.Basis, check.BasisAmount, check.Limits.Select(l => new QuoteCapLimit(l.Code, l.Amount, l.Limit, l.Pct, l.MaxPct, l.Passed)).ToList(),
            used.Select(u => new QuoteRuleVersion(u.RuleCode, u.VersionId, u.VersionNo)).ToList(), facts, EngineVersion);
    }

    // ------------------------------------------------------------------ IPropertySalesDirectory

    public async Task<IReadOnlyList<PropertySaleInfo>> UnitsAsync(IReadOnlyCollection<long> propertyIds, IReadOnlyCollection<long> subdivisionIds,
        CancellationToken ct = default)
    {
        if (propertyIds.Count == 0 && subdivisionIds.Count == 0) return [];
        var ids = propertyIds.Distinct().DefaultIfEmpty(-1).ToArray();
        var subs = subdivisionIds.Distinct().DefaultIfEmpty(-1).ToArray();
        return (await QueryAsync<PropertySaleInfo>("""
            SELECT Id, LegalEntityId, ProjectId, SubdivisionId, PropertyCode, SalesStatus, StatusVersion, ForeignBuyerEligible, ActiveTransactionId
            FROM prop.Property WHERE IsDeleted = 0 AND (Id IN @ids OR SubdivisionId IN @subs) ORDER BY PropertyCode;
            """, new { ids, subs })).ToList();
    }

    public Task<PropertySaleInfo?> GetAsync(long propertyId, CancellationToken ct = default) =>
        FirstAsync<PropertySaleInfo>("""
            SELECT Id, LegalEntityId, ProjectId, SubdivisionId, PropertyCode, SalesStatus, StatusVersion, ForeignBuyerEligible, ActiveTransactionId
            FROM prop.Property WHERE Id = @propertyId AND IsDeleted = 0;
            """, new { propertyId });

    public async Task<IReadOnlyDictionary<long, string>> CodesAsync(IReadOnlyCollection<long> propertyIds, CancellationToken ct = default)
    {
        if (propertyIds.Count == 0) return new Dictionary<long, string>();
        var ids = propertyIds.Distinct().ToArray();
        return (await QueryAsync<(long Id, string PropertyCode)>("SELECT Id, PropertyCode FROM prop.Property WHERE Id IN @ids;", new { ids }))
            .ToDictionary(x => x.Id, x => x.PropertyCode);
    }

    public Task<int> AdjustOpenDefectsAsync(long propertyId, int delta, CancellationToken ct = default) =>
        ScalarAsync<int>("""
            DECLARE @u bigint = TRY_CAST(SESSION_CONTEXT(N'UserId') AS bigint);
            EXEC prop.usp_AdjustOpenDefectCount @PropertyId = @propertyId, @Delta = @delta, @UserId = @u;
            """, new { propertyId, delta });

    public Task<int> AdjustOpenComplaintsAsync(long propertyId, int delta, CancellationToken ct = default) =>
        ScalarAsync<int>("""
            DECLARE @u bigint = TRY_CAST(SESSION_CONTEXT(N'UserId') AS bigint);
            EXEC prop.usp_AdjustOpenComplaintCount @PropertyId = @propertyId, @Delta = @delta, @UserId = @u;
            """, new { propertyId, delta });

    public Task<PropertyStatusSnapshot?> StatusesAsync(long propertyId, CancellationToken ct = default) =>
        FirstAsync<PropertyStatusSnapshot>("""
            SELECT Id, LegalEntityId, ProjectId, SubdivisionId, PropertyCode, SalesStatus, ConstructionStatus, HandoverStatus, OccupancyStatus, WarrantyStatus,
                   StatusVersion, ActiveTransactionId
            FROM prop.Property WHERE Id = @propertyId AND IsDeleted = 0;
            """, new { propertyId });

    private Task<LineRow?> ActiveLineAsync(long propertyId) =>
        FirstAsync<LineRow>("""
            SELECT TOP (1) l.Id, l.PriceListVersionId, l.PriceExVat, l.LandValueDeductible FROM prop.PriceListLine l
            JOIN prop.PriceListVersion v ON v.Id = l.PriceListVersionId AND v.Status = 'ACTIVE' AND v.IsDeleted = 0
            JOIN prop.PriceList pl ON pl.Id = v.PriceListId AND pl.IsDeleted = 0 AND pl.Status = 'ACTIVE'
            WHERE l.PropertyId = @propertyId ORDER BY v.ActivatedAt DESC, l.Id DESC;
            """, new { propertyId });

    private sealed record PropRow(long Id, long LegalEntityId, long ProjectId, long SubdivisionId, long PropertyTypeId, string? FloorNo, string? Direction,
        string PriceAreaBasis, decimal? NetAreaM2, decimal? GrossAreaM2, decimal? LandAreaM2, decimal? FloorAreaM2, string TypeCode, string Category);

    private sealed record LineRow(long Id, long PriceListVersionId, decimal PriceExVat, decimal LandValueDeductible);

    private sealed record PlanRow(long Id, long ProjectId, string PlanCode, string PlanType, int VersionNo, DateOnly EffectiveFrom, DateOnly? EffectiveTo,
        string Status);

    private sealed record PolicyRow(long Id, string PolicyCode, string PolicyName, int VersionNo, DateOnly EffectiveFrom, DateOnly? EffectiveTo, int Priority,
        bool Stackable, string? StackGroup, string ConditionJson, string CalculationJson, decimal? MaxValuePct);
}
