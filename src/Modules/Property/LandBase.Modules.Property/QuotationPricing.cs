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
///  5b. (ADR-092) when the payment method names a price formula (group PRICE_BY_PAYMENT_METHOD), the approved version of that formula
///      effective on the quote date returns the price after discount ex VAT in place of list price − policies; the policy result is offered to
///      it as QUOTE.* system values. A formula error is the engine's error – never a silent fall back to the policy price;
///  9. schedule of the APPROVED payment plan template effective on the quote date and the COL_PAYMENT_CAPS check.
/// Pure reads – nothing is written; the caller stores the result and the rule versions used.
/// </summary>
internal sealed class QuotationPricing(IDbSession db, IProjectDirectory projects, IBusinessRules rules, IFormulaEngine formulas) : RepositoryBase(db), IQuotationPricing,
    IPropertySalesDirectory, IPropertyCounters, IPromotionCatalog, IPropertyConstructionScope
{
    public async Task<IReadOnlyList<PromotionInfo>> CurrentAsync(long projectId, CancellationToken ct = default)
    {
        var rows = (await QueryAsync<(long Id, string PolicyCode, string PolicyName, string PolicyType, int VersionNo, string Status, DateOnly EffectiveFrom,
            DateOnly? EffectiveTo, string? StackGroup, string CalculationJson)>("""
            SELECT Id, PolicyCode, PolicyName, PolicyType, VersionNo, Status, EffectiveFrom, EffectiveTo, StackGroup, CalculationJson FROM prop.SalesPolicy
            WHERE ProjectId = @projectId AND IsDeleted = 0 AND Status IN ('APPROVED','RETIRED');
            """, new { projectId })).GroupBy(x => x.PolicyCode).Select(g => g.MaxBy(x => x.VersionNo)).OrderBy(x => x.PolicyCode, StringComparer.Ordinal);
        return rows.Select(x =>
        {
            var calc = SalesPolicyDsl.ParseCalculation(x.CalculationJson);
            return new PromotionInfo(x.Id, x.PolicyCode, x.PolicyName, x.PolicyType, x.VersionNo, x.Status, x.EffectiveFrom, x.EffectiveTo, x.StackGroup,
                calc.Effect, calc.Quota);
        }).ToList();
    }

    public const string EngineVersion = "Q1.0";

    public async Task<long?> ActivePriceLineIdAsync(long propertyId, CancellationToken ct = default) =>
        (await ActiveLineAsync(propertyId))?.Id;

    public async Task<PropertyRuleFacts?> RuleFactsAsync(long propertyId, CancellationToken ct = default)
    {
        var p = await FirstAsync<PropTypeRow>("""
            SELECT p.Id, p.PropertyTypeId, t.TypeCode FROM prop.Property p JOIN prop.PropertyType t ON t.Id = p.PropertyTypeId
            WHERE p.Id = @propertyId AND p.IsDeleted = 0;
            """, new { propertyId });
        if (p is null) return null;
        var line = await ActiveLineAsync(propertyId);
        return new PropertyRuleFacts(p.Id, p.PropertyTypeId, p.TypeCode, line?.Id, line?.PriceExVat);
    }

    private sealed record PropTypeRow(long Id, long PropertyTypeId, string TypeCode);

    public async Task<QuotePricing> PriceAsync(QuotePricingRequest r, CancellationToken ct = default)
    {
        var p = await FirstAsync<PropRow>("""
            SELECT p.Id, p.LegalEntityId, p.ProjectId, p.SubdivisionId, p.PropertyTypeId, p.FloorNo, p.Direction, p.PriceAreaBasis, p.NetAreaM2,
                   p.GrossAreaM2, p.LandAreaM2, p.FloorAreaM2, t.TypeCode, t.Category, p.PropertyCode, p.PhaseId
            FROM prop.Property p JOIN prop.PropertyType t ON t.Id = p.PropertyTypeId WHERE p.Id = @PropertyId AND p.IsDeleted = 0;
            """, new { r.PropertyId }) ?? throw new NotFoundException("Sản phẩm", r.PropertyId);
        var line = await ActiveLineAsync(p.Id)
                   ?? throw new BusinessRuleException("PROP_PRICE_NOT_ACTIVE", "Căn chưa có giá trong bảng giá đang hiệu lực.");
        var plan = await FirstAsync<PlanRow>("""
            SELECT Id, ProjectId, PlanCode, PlanType, VersionNo, EffectiveFrom, EffectiveTo, Status, PlanName, PriceFormulaCode FROM prop.PaymentPlanTemplate
            WHERE Id = @PaymentPlanTemplateId AND IsDeleted = 0;
            """, new { r.PaymentPlanTemplateId });
        if (plan is null || plan.ProjectId != p.ProjectId || plan.Status != "APPROVED" || plan.EffectiveFrom > r.QuoteDate
            || (plan.EffectiveTo is { } to && to < r.QuoteDate))
            throw new BusinessRuleException("SAL_PAYMENT_PLAN_NOT_AVAILABLE",
                "Phương thức thanh toán không thuộc dự án, chưa được duyệt hoặc không hiệu lực vào ngày báo giá.");

        // Facts (03 §5.2): property facts from the property, plan facts from the template, the rest from the caller.
        var facts = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (k, v) in r.Facts)
        {
            if (k.StartsWith("property.", StringComparison.Ordinal) || k.StartsWith("plan.", StringComparison.Ordinal)
                || k.StartsWith("priceList.", StringComparison.Ordinal) || k is "date.quote" or "quotation.hasPolicy")
                throw new InvalidOperationException($"Fact {k} is computed by the calculator.");
            if (!SalesPolicyDsl.Facts.ContainsKey(k.EndsWith("#provisional", StringComparison.Ordinal) ? k[..^12] : k))
                throw new InvalidOperationException($"Unknown fact {k}.");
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
        facts["property.code"] = p.PropertyCode;
        facts["property.floorNumber"] = FloorNumber(p.FloorNo);
        facts["property.phaseCode"] = p.PhaseId is { } phaseId ? await projects.GetPhaseCodeAsync(phaseId, ct) : null;
        facts["priceList.code"] = line.PriceListCode;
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

        var stackingRule = await rules.ResolveAsync(PromotionStackingRule.Code, new RuleScope(p.LegalEntityId, p.ProjectId), r.QuoteDate, ct);
        PromotionStacking? stacking = null;
        if (stackingRule is not null)
        {
            stacking = PromotionStackingRule.Parse(stackingRule.ValueJson);
            if (used.All(u => u.VersionId != stackingRule.VersionId)) used.Add(stackingRule);
        }

        const string policySelect = """
            SELECT Id, ProjectId, PolicyCode, PolicyName, VersionNo, EffectiveFrom, EffectiveTo, Priority, Stackable, StackGroup, ConditionJson, CalculationJson,
                   MaxValuePct, Status
            FROM prop.SalesPolicy
            """;
        var policyRows = (await QueryAsync<PolicyRow>($"""
            {policySelect}
            WHERE ProjectId = @ProjectId AND IsDeleted = 0 AND Status = 'APPROVED' AND EffectiveFrom <= @QuoteDate
              AND (EffectiveTo IS NULL OR EffectiveTo >= @QuoteDate);
            """, new { p.ProjectId, r.QuoteDate })).GroupBy(x => x.PolicyCode).Select(g => g.MaxBy(x => x.VersionNo)!).ToList();
        // Simulator (ADR-083): draft / pending versions tried in place of the approved version of the same code. Never for a stored quotation.
        var drafts = (r.DraftPolicyIds ?? []).Distinct().ToArray();
        if (drafts.Length > 0)
        {
            var draftRows = (await QueryAsync<PolicyRow>($"{policySelect} WHERE Id IN @drafts AND IsDeleted = 0;", new { drafts })).ToList();
            if (draftRows.Count != drafts.Length || draftRows.Any(d => d.ProjectId != p.ProjectId || d.Status is not ("DRAFT" or "PENDING_APPROVAL"))
                || draftRows.GroupBy(d => d.PolicyCode).Any(g => g.Count() > 1))
                throw ValidationException.For("draftPolicyIds", "Chỉ chọn phiên bản nháp/chờ duyệt của cùng dự án, mỗi mã một phiên bản.");
            policyRows = policyRows.Where(x => draftRows.All(d => d.PolicyCode != x.PolicyCode)).Concat(draftRows).ToList();
        }
        var candidates = policyRows.Select(x => new PolicyCandidate(x.Id, x.PolicyCode, x.VersionNo, x.Priority, x.Stackable, x.StackGroup,
            x.EffectiveFrom, x.EffectiveTo, SalesPolicyDsl.ParseCondition(x.ConditionJson), SalesPolicyDsl.ParseCalculation(x.CalculationJson),
            x.MaxValuePct)).ToList();

        var planLines = (await QueryAsync<PlanLine>("""
            SELECT SeqNo, LineName, TriggerType, DaysOffset, FixedDate, MilestoneCode, BasisType, Pct, Amount, Component, GraceDays, DueTermText
            FROM prop.PaymentPlanTemplateLine WHERE TemplateId = @Id ORDER BY SeqNo;
            """, new { plan.Id })).ToList();
        PaymentScheduleCalculator.Validate(planLines);
        facts["plan.pctDueWithinDays"] = DueCurveOf(planLines, r.ExpectedSignDate ?? r.QuoteDate, rounding);
        var shares = planLines.Where(l => l.BasisType == "PCT_OF_PRICE_EX_VAT").ToDictionary(l => l.SeqNo, l => l.Pct!.Value);
        var evaluation = PolicyEvaluator.Evaluate(candidates, new PolicyEvaluationInput(line.PriceExVat, r.QuoteDate, facts, r.ManualValues, rounding,
            stacking, r.Usage, shares));
        facts["quotation.hasPolicy"] = evaluation.Applied.Select(a => a.PolicyCode).ToArray();
        if (evaluation.NetPriceExVat <= 0)
            throw new BusinessRuleException("SAL_DISCOUNT_EXCEEDS_LIMIT", "Chiết khấu làm giá sau chiết khấu bằng 0.");

        // ADR-092: the payment method's price formula sets the price after discount; the discount shown becomes list − formula price.
        var net = evaluation.NetPriceExVat;
        var discountTotal = evaluation.DiscountTotal;
        var discountPct = evaluation.DiscountPctOfList;
        QuotePriceFormula? priceFormula = null;
        decimal? approvalPct = null;
        var exceedsMaxTotal = evaluation.ExceedsMaxTotal;
        var exceedRole = evaluation.ExceedsMaxTotal ? stacking?.ExceedApproverRole : null;
        if (plan.PriceFormulaCode is { } formulaCode)
        {
            // ADR-094 (BQ-198 / BQ-199): the business's settings for formula prices (not configured = recommended defaults).
            var settingsRule = await rules.ResolveAsync(PriceFormulaSettings.Code, new RuleScope(p.LegalEntityId, p.ProjectId), r.QuoteDate, ct);
            var settings = settingsRule is null ? PriceFormulaSettings.Default : PriceFormulaSettings.Parse(settingsRule.ValueJson);
            if (settingsRule is not null && used.All(u => u.VersionId != settingsRule.VersionId)) used.Add(settingsRule);
            priceFormula = await PriceFormulaAsync(formulaCode, r.QuoteDate, p.LegalEntityId, p.ProjectId, p.Id, plan.Id, r.TransactionId, line.PriceExVat,
                line.LandValueDeductible, evaluation, settings, ct);
            net = priceFormula.Value;
            discountTotal = line.PriceExVat - net;
            discountPct = Math.Round(discountTotal / line.PriceExVat * 100m, 4, MidpointRounding.AwayFromZero);
            // BQ-199: the individual approval limit sees the policy discount only (a published payment-method price is not an exception) …
            approvalPct = settings.CountInDiscountApprovalLimit ? discountPct : Math.Min(evaluation.DiscountPctOfList, discountPct);
            // … but the total discount incl. the formula counts against the maximum total discount of the project (floor of the price).
            if (settings.CountInTotalDiscountCap && stacking?.MaxTotalDiscountPct is { } maxTotal && discountPct > maxTotal)
            {
                if (stacking.OnExceed != PromotionStacking.RequireApproval || stacking.ExceedApproverRole is null)
                    throw new BusinessRuleException("PROP_PRICE_FORMULA_ABOVE_MAX_DISCOUNT",
                        $"Giá theo công thức {priceFormula.Code} v{priceFormula.VersionNo} giảm {discountPct:0.##}% so với giá niêm yết, vượt tổng chiết khấu tối đa " +
                        $"{maxTotal:0.##}% của dự án ({PromotionStackingRule.Code}).",
                        new Dictionary<string, string[]>
                        {
                            ["formulaCode"] = [priceFormula.Code], ["discountPct"] = [discountPct.ToString(System.Globalization.CultureInfo.InvariantCulture)],
                            ["maxTotalDiscountPct"] = [maxTotal.ToString(System.Globalization.CultureInfo.InvariantCulture)],
                        });
                exceedsMaxTotal = true;
                exceedRole = stacking.ExceedApproverRole;
            }
        }
        var land = vat.LandDeductionMethod == PriceCalculator.LandDeductionNone ? 0m : Math.Min(line.LandValueDeductible, net);
        var price = PriceCalculator.Calculate(new PriceLineInput(p.Id, null, net, land, null, null), priced, vat, fund, rounding);

        var items = PaymentScheduleCalculator.Generate(planLines, price.PriceExVat, price.VatAmount, price.MaintenanceFee, 0m, r.ExpectedSignDate, rounding);
        var check = PaymentScheduleCalculator.CheckCaps(items, caps, price.PriceExVat, price.VatAmount, 0m);

        var names = policyRows.ToDictionary(x => x.Id, x => x.PolicyName);
        return new QuotePricing(p.Id, p.ProjectId, p.LegalEntityId, line.Id, line.PriceListVersionId, plan.Id, plan.PlanCode, plan.PlanType, plan.VersionNo,
            line.PriceExVat, discountTotal, discountPct, evaluation.HasManualDiscount, price.PriceExVat, price.LandValueDeductible,
            price.VatAmount, price.MaintenanceFee, price.TotalPrice,
            evaluation.Lines.Select(l => new QuotePolicyLine(l.PolicyId, l.PolicyCode, names.GetValueOrDefault(l.PolicyId, l.PolicyCode), l.VersionNo,
                l.ApplyOrder, l.Effect, l.Result, l.BaseAmount, l.Amount, l.Capped, l.Manual, l.Detail, l.StackGroup, l.Benefit, l.Quota,
                l.InstallmentSeqNo, l.DisplaySeqNo, l.Conditional, l.ConditionNote)).ToList(),
            items.Select(i => new QuoteInstallment(i.SeqNo, i.LineName, i.TriggerType, i.Component, i.MilestoneCode, i.PrincipalExVat, i.Vat, i.AmountDue,
                i.DueDate, i.DueTermText)).ToList(),
            check.Basis, check.BasisAmount, check.Limits.Select(l => new QuoteCapLimit(l.Code, l.Amount, l.Limit, l.Pct, l.MaxPct, l.Passed)).ToList(),
            used.Select(u => new QuoteRuleVersion(u.RuleCode, u.VersionId, u.VersionNo)).ToList(), facts, EngineVersion, evaluation.NonPriceBenefitTotal,
            evaluation.MaxTotalDiscountPct ?? stacking?.MaxTotalDiscountPct, exceedsMaxTotal, exceedsMaxTotal ? exceedRole : null)
        { PlanName = plan.PlanName, PriceFormula = priceFormula, ApprovalDiscountPctOfList = approvalPct };
    }

    /// <summary>System values of the quotation being priced offered to a price formula (ADR-092, declared in <see cref="PropertyFormulaFields"/>).</summary>
    internal const string QuoteListPrice = "QUOTE.LIST_PRICE_EX_VAT", QuotePolicyDiscount = "QUOTE.POLICY_DISCOUNT_TOTAL",
        QuotePolicyNet = "QUOTE.POLICY_NET_PRICE_EX_VAT", QuoteDate = "QUOTE.QUOTE_DATE",
        QuoteLandValue = "QUOTE.LAND_VALUE_DEDUCTIBLE";   // BQ-194: the land money of the product = its price-list line

    /// <summary>
    /// The price after discount ex VAT from the payment method's formula (ADR-092), evaluated by the engine without a snapshot (the caller stores
    /// one with the document). The result must be a number above 0 and not above the list price (a surcharge is not supported –
    /// PROP_PRICE_FORMULA_OUT_OF_RANGE); engine errors (FORMULA_NOT_CONFIGURED, FORMULA_INPUT_MISSING, FORMULA_DIVIDE_BY_ZERO …) propagate.
    /// </summary>
    private async Task<QuotePriceFormula> PriceFormulaAsync(string code, DateOnly asOf, long legalEntityId, long projectId, long propertyId, long planId,
        long? transactionId, decimal listPrice, decimal landValue, PolicyEvaluationResult evaluation, PriceFormulaSettings settings, CancellationToken ct)
    {
        var system = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [QuoteListPrice] = listPrice, [QuotePolicyDiscount] = evaluation.DiscountTotal, [QuotePolicyNet] = evaluation.NetPriceExVat, [QuoteDate] = asOf,
            [QuoteLandValue] = landValue,
        };
        var request = new FormulaEvaluationRequest(code, asOf, new Dictionary<string, object?>(), legalEntityId, projectId,
            QuotePriceFormula.EntityRefs(propertyId, planId, transactionId), null, null, system);
        var result = await formulas.EvaluateAsync(request, ct);
        if (result.Value is not decimal value)
            throw new BusinessRuleException("FORMULA_RESULT_TYPE_MISMATCH", $"Công thức giá {result.FormulaCode} không trả về số tiền.");
        // ADR-094 (BQ-198): above the list price only when the business allows it, up to its ceiling.
        var ceiling = settings.AllowAboveListPrice && settings.MaxAboveListPct is { } above ? listPrice * (1m + above / 100m) : listPrice;
        if (value <= 0 || value > ceiling)
            throw new BusinessRuleException("PROP_PRICE_FORMULA_OUT_OF_RANGE",
                $"Công thức giá {result.FormulaCode} v{result.VersionNo} trả về {value:#,##0.####} – giá sau chiết khấu phải lớn hơn 0 và không vượt "
                + (ceiling == listPrice ? $"giá niêm yết {listPrice:#,##0}." : $"{ceiling:#,##0} (giá niêm yết + {settings.MaxAboveListPct:0.##}% theo {PriceFormulaSettings.Code})."),
                new Dictionary<string, string[]>
                {
                    ["formulaCode"] = [result.FormulaCode], ["value"] = [value.ToString(System.Globalization.CultureInfo.InvariantCulture)],
                    ["listPriceExVat"] = [listPrice.ToString(System.Globalization.CultureInfo.InvariantCulture)],
                });
        return new QuotePriceFormula(result.FormulaCode, result.VersionId, result.VersionNo, asOf, value, evaluation.NetPriceExVat, legalEntityId, projectId,
            propertyId, planId, system, result.Inputs, result.Trace)
        {
            TransactionId = transactionId,
            AboveListPct = value > listPrice ? Math.Round((value - listPrice) / listPrice * 100m, 4, MidpointRounding.AwayFromZero) : null,
            SurchargeAccounting = value > listPrice ? settings.SurchargeAccounting : null,
        };
    }

    /// <summary>"12", "12A" → 12; "G", "B1" → null (a floor range needs a numeric floor).</summary>
    internal static decimal? FloorNumber(string? floorNo)
    {
        if (string.IsNullOrWhiteSpace(floorNo)) return null;
        var digits = new string(floorNo.Trim().TakeWhile(char.IsDigit).ToArray());
        return digits.Length is > 0 and <= 4 ? decimal.Parse(digits, System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// Cumulative % of the principal ex VAT falling due N days after signing (fact plan.pctDueWithinDays): the template's schedule on a sample price
    /// (1 tỷ, VAT 0), ON_SIGNING = day 0, DAYS_AFTER_SIGNING = its offset, FIXED_DATE = days from the (expected) signing date; milestone, handover
    /// and certificate installments have no date and never count.
    /// </summary>
    internal static DueCurve DueCurveOf(IReadOnlyList<PlanLine> lines, DateOnly signDate, RoundingRule rounding)
    {
        const decimal sample = 1_000_000_000m;
        var items = PaymentScheduleCalculator.Generate(lines, sample, 0m, 0m, 0m, signDate, rounding);
        var byLine = lines.ToDictionary(l => l.SeqNo);
        var points = new List<DuePoint>();
        foreach (var i in items.Where(i => i.Component == "PRINCIPAL"))
        {
            var l = byLine[i.SeqNo];
            int? day = l.TriggerType switch
            {
                "ON_SIGNING" => 0,
                "DAYS_AFTER_SIGNING" => l.DaysOffset,
                "FIXED_DATE" => Math.Max(0, l.FixedDate!.Value.DayNumber - signDate.DayNumber),
                _ => null,
            };
            if (day is { } d) points.Add(new DuePoint(d, Math.Round(i.PrincipalExVat / sample * 100m, 4, MidpointRounding.AwayFromZero)));
        }
        return new DueCurve(points.OrderBy(x => x.Day).ToList());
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

    public Task<PropertyDocumentFacts?> DocumentFactsAsync(long propertyId, CancellationToken ct = default) =>
        FirstAsync<PropertyDocumentFacts>("""
            SELECT p.Id, p.SubdivisionId, p.PropertyCode, t.TypeCode, t.TypeName, t.Category, p.FloorNo, p.UnitNo, p.Direction, p.ViewDescription,
                   p.Bedrooms, p.Bathrooms, p.NetAreaM2, p.GrossAreaM2, p.LandAreaM2, p.FloorAreaM2, p.LandUseTerm
            FROM prop.Property p JOIN prop.PropertyType t ON t.Id = p.PropertyTypeId
            WHERE p.Id = @propertyId AND p.IsDeleted = 0;
            """, new { propertyId });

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
        ScalarAsync<int>($"""
            DECLARE @u bigint = TRY_CAST({SqlCompat.SessionContext("UserId")} AS bigint);
            EXEC prop.usp_AdjustOpenDefectCount @PropertyId = @propertyId, @Delta = @delta, @UserId = @u;
            """, new { propertyId, delta });

    public Task<int> AdjustOpenComplaintsAsync(long propertyId, int delta, CancellationToken ct = default) =>
        ScalarAsync<int>($"""
            DECLARE @u bigint = TRY_CAST({SqlCompat.SessionContext("UserId")} AS bigint);
            EXEC prop.usp_AdjustOpenComplaintCount @PropertyId = @propertyId, @Delta = @delta, @UserId = @u;
            """, new { propertyId, delta });

    // ------------------------------------------------------------------ IPropertyConstructionScope (LD-026)

    public async Task<IReadOnlyList<ConstructionUnit>> UnitsAsync(long projectId, IReadOnlyCollection<long>? subdivisionIds, int? floorFrom, int? floorTo,
        IReadOnlyCollection<long>? propertyIds, CancellationToken ct = default)
    {
        if (subdivisionIds is { Count: 0 } || propertyIds is { Count: 0 }) return [];
        return (await QueryAsync<ConstructionUnit>("""
            SELECT Id, ProjectId, SubdivisionId, PropertyCode, FloorNo, ConstructionStatus FROM prop.Property
            WHERE ProjectId = @projectId AND IsDeleted = 0
              AND (@anySub = 1 OR SubdivisionId IN @subs) AND (@anyUnit = 1 OR Id IN @ids)
              AND (@floorFrom IS NULL OR TRY_CAST(FloorNo AS int) BETWEEN @floorFrom AND @floorTo)
            ORDER BY PropertyCode;
            """, new
        {
            projectId, anySub = subdivisionIds is null, subs = (subdivisionIds ?? []).Distinct().DefaultIfEmpty(-1).ToArray(),
            anyUnit = propertyIds is null, ids = (propertyIds ?? []).Distinct().DefaultIfEmpty(-1).ToArray(), floorFrom, floorTo = floorTo ?? floorFrom,
        })).ToList();
    }

    public Task<PropertyStatusSnapshot?> StatusesAsync(long propertyId, CancellationToken ct = default) =>
        FirstAsync<PropertyStatusSnapshot>("""
            SELECT Id, LegalEntityId, ProjectId, SubdivisionId, PropertyCode, SalesStatus, ConstructionStatus, HandoverStatus, OccupancyStatus, WarrantyStatus,
                   StatusVersion, ActiveTransactionId
            FROM prop.Property WHERE Id = @propertyId AND IsDeleted = 0;
            """, new { propertyId });

    private Task<LineRow?> ActiveLineAsync(long propertyId) =>
        FirstAsync<LineRow>("""
            SELECT TOP (1) l.Id, l.PriceListVersionId, l.PriceExVat, l.LandValueDeductible, pl.PriceListCode FROM prop.PriceListLine l
            JOIN prop.PriceListVersion v ON v.Id = l.PriceListVersionId AND v.Status = 'ACTIVE' AND v.IsDeleted = 0
            JOIN prop.PriceList pl ON pl.Id = v.PriceListId AND pl.IsDeleted = 0 AND pl.Status = 'ACTIVE'
            WHERE l.PropertyId = @propertyId ORDER BY v.ActivatedAt DESC, l.Id DESC;
            """, new { propertyId });

    private sealed record PropRow(long Id, long LegalEntityId, long ProjectId, long SubdivisionId, long PropertyTypeId, string? FloorNo, string? Direction,
        string PriceAreaBasis, decimal? NetAreaM2, decimal? GrossAreaM2, decimal? LandAreaM2, decimal? FloorAreaM2, string TypeCode, string Category,
        string PropertyCode, long? PhaseId);

    private sealed record LineRow(long Id, long PriceListVersionId, decimal PriceExVat, decimal LandValueDeductible, string PriceListCode);

    private sealed record PlanRow(long Id, long ProjectId, string PlanCode, string PlanType, int VersionNo, DateOnly EffectiveFrom, DateOnly? EffectiveTo,
        string Status, string PlanName, string? PriceFormulaCode);

    private sealed record PolicyRow(long Id, long ProjectId, string PolicyCode, string PolicyName, int VersionNo, DateOnly EffectiveFrom, DateOnly? EffectiveTo,
        int Priority, bool Stackable, string? StackGroup, string ConditionJson, string CalculationJson, decimal? MaxValuePct, string Status);
}
