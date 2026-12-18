using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Sales;

/// <param name="PropertyIds">1–20 units of one project (a bulk deal: deal.unitCount includes them).</param>
/// <param name="DraftPolicyIds">DRAFT / PENDING_APPROVAL versions to try in place of the approved version of the same code (before activation).</param>
/// <param name="Channel">DIRECT or AGENCY (then AgencyPartnerId).</param>
public sealed record PromotionSimulationRequest(IReadOnlyList<long>? PropertyIds, long? PaymentPlanTemplateId, long? CustomerId, string? Channel,
    long? AgencyPartnerId, IReadOnlyList<long>? DraftPolicyIds, DateOnly? QuoteDate, DateOnly? ExpectedSignDate, Dictionary<string, decimal>? ManualValues);

public sealed record PromotionSimulationUnit(long PropertyId, QuotePricing? Pricing, DiscountDecision? DiscountApproval, string? ErrorCode, string? Error);

public sealed record PromotionSimulationDto(DateOnly QuoteDate, IReadOnlyList<PromotionSimulationUnit> Units, decimal ListPriceExVat, decimal DiscountTotal,
    decimal NetPriceExVat, decimal TotalPrice, decimal NonPriceBenefitTotal, IReadOnlyList<string> Warnings, string Note);

public sealed record PromotionUsageRow(string PolicyCode, string? PolicyName, string? PolicyType, int? VersionNo, string? Status, string? Effect,
    PromotionQuota? Quota, int ReservedUnits, int ConfirmedUnits, int ReleasedUnits, decimal ReservedAmount, decimal ConfirmedAmount,
    int? RemainingUnits, decimal? RemainingAmount);

/// <summary>
/// Promotions in M09 (ADR-083): the read-only simulator (units + customer + payment method → the full price breakdown of the quotation calculator,
/// with draft policies tried before they are submitted / activated, quotas counted) and the usage report per policy. Nothing is written: the
/// simulator is not a quotation, reserves nothing and grants no discount; AI never calls it to apply or approve anything.
/// </summary>
public sealed class PromotionService(IPermissionChecker permissions, IProjectAccess access, IPropertySalesDirectory properties, IQuotationPricing pricing,
    IPromotionCatalog catalog, TransactionService transactions, PromotionFacts facts, PromotionLedger ledger, IBusinessRules rules, IClock clock,
    IDbSession db) : RepositoryBase(db)
{
    public async Task<PromotionSimulationDto> SimulateAsync(PromotionSimulationRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.SalesPolicyView);
        var ids = (r.PropertyIds ?? []).Distinct().ToList();
        if (ids.Count is 0 or > 20) throw ValidationException.For("propertyIds", "Chọn từ 1 đến 20 căn.");
        var planId = r.PaymentPlanTemplateId ?? throw ValidationException.For("paymentPlanTemplateId", "Bắt buộc.");
        var channel = Input.OneOf(r.Channel ?? "DIRECT", "channel", ["DIRECT", "AGENCY"]);
        if (channel == "AGENCY" && r.AgencyPartnerId is null) throw ValidationException.For("agencyPartnerId", "Bắt buộc với kênh đại lý.");
        if (channel == "DIRECT" && r.AgencyPartnerId is not null) throw ValidationException.For("agencyPartnerId", "Chỉ dùng với kênh đại lý.");
        var today = clock.BusinessToday;
        var date = r.QuoteDate ?? today;
        if (date < today.AddYears(-1) || date > today.AddYears(1)) throw ValidationException.For("quoteDate", "Trong vòng 1 năm quanh hôm nay.");
        var manual = Input.ManualValues(r.ManualValues);

        var units = await properties.UnitsAsync(ids, [], ct);
        var scope = await access.ForPermissionAsync(PropertyPermissions.SalesPolicyView, ct);
        if (units.Count != ids.Count || units.Any(u => !scope.Allows(u.ProjectId))) throw new NotFoundException("Sản phẩm", ids.Except(units.Select(u => u.Id)).FirstOrDefault());
        if (units.Select(u => u.ProjectId).Distinct().Count() != 1) throw ValidationException.For("propertyIds", "Các căn phải cùng một dự án.");
        var projectId = units[0].ProjectId;

        var baseFacts = new Dictionary<string, object?>(StringComparer.Ordinal) { ["channel"] = channel };
        if (r.CustomerId is { } cid)
        {
            var c = await transactions.CustomerAsync(cid, units[0].LegalEntityId, ct);
            baseFacts["customer.type"] = c.CustomerType;
            baseFacts["customer.segment"] = c.SegmentCode;
            baseFacts["customer.isForeigner"] = c.IsForeigner;
        }
        await facts.AddAsync(baseFacts, projectId, r.CustomerId, null, r.AgencyPartnerId, ids.Count, ct);
        var usage = await ledger.UsageAsync(projectId, r.CustomerId, null);
        var discountRule = await rules.ResolveAsync(SalesRules.DiscountApproval, new RuleScope(units[0].LegalEntityId, projectId), date, ct);
        var approval = discountRule is null ? null : SalesPolicies.ParseDiscount(discountRule.ValueJson);

        var results = new List<PromotionSimulationUnit>();
        foreach (var u in units.OrderBy(u => u.PropertyCode, StringComparer.Ordinal))
        {
            try
            {
                var priced = await pricing.PriceAsync(new QuotePricingRequest(u.Id, planId, date, r.ExpectedSignDate, baseFacts, manual, usage,
                    r.DraftPolicyIds), ct);
                DiscountDecision? decision = null;
                if (approval is not null)
                {
                    decision = approval.Decide(priced.DiscountPctOfList, priced.HasManualDiscount);
                    if (priced.ExceedsMaxTotal) decision = SalesPolicies.RequireAtLeast(decision, priced.ExceedApproverRole);
                }
                results.Add(new PromotionSimulationUnit(u.Id, priced, decision, null, null));
            }
            catch (BusinessRuleException e)
            {
                results.Add(new PromotionSimulationUnit(u.Id, null, null, e.Code, e.Message));
            }
        }
        var ok = results.Where(x => x.Pricing is not null).Select(x => x.Pricing!).ToList();
        var warnings = new List<string>();
        if (approval is null) warnings.Add($"{SalesRules.DiscountApproval} chưa được duyệt: chưa xác định được cấp duyệt chiết khấu.");
        if (results.Any(x => x.DiscountApproval?.ExceedsLimit == true)) warnings.Add("Có căn có chiết khấu vượt bậc cao nhất của SAL_DISCOUNT_APPROVAL: không lập được báo giá.");
        if (results.Any(x => x.ErrorCode is not null)) warnings.Add("Có căn không tính được giá (xem từng căn).");
        return new PromotionSimulationDto(date, results, ok.Sum(x => x.PriceExVat), ok.Sum(x => x.DiscountTotal), ok.Sum(x => x.NetPriceExVat),
            ok.Sum(x => x.TotalPrice), ok.Sum(x => x.NonPriceBenefitTotal), warnings,
            "Mô phỏng chỉ đọc: không phải báo giá, không giữ suất khuyến mãi, không cấp chiết khấu. Suất/ngân sách tính theo số đã giữ/xác nhận lúc mô phỏng; " +
            "mỗi căn được tính như một báo giá riêng (căn sau không trừ suất của căn trước).");
    }

    /// <summary>Quota usage per policy of a project: reserved (counting now), confirmed (deposit made), released; remaining against the quota.</summary>
    public async Task<IReadOnlyList<PromotionUsageRow>> UsageAsync(long projectId, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.SalesPolicyView);
        if (!(await access.ForPermissionAsync(PropertyPermissions.SalesPolicyView, ct)).Allows(projectId)) throw new NotFoundException("Dự án", projectId);
        if (from is { } f && to is { } t && t < f) throw ValidationException.For("to", "Đến ngày ≥ từ ngày.");
        var now = clock.UtcNow;
        var stats = (await QueryAsync<(string PolicyCode, int ReservedUnits, int ConfirmedUnits, int ReleasedUnits, decimal ReservedAmount, decimal ConfirmedAmount)>("""
            WITH x AS (
                SELECT PolicyCode, TransactionId, MAX(Amount) AS Amount,
                       MAX(CASE WHEN Status = 'CONFIRMED' THEN 2 WHEN Status = 'RESERVED' AND (ExpiresAt IS NULL OR ExpiresAt > @now) THEN 1 ELSE 0 END) AS State
                FROM sal.PromotionReservation
                WHERE ProjectId = @projectId AND IsDeleted = 0
                  AND (@from IS NULL OR CAST(DATEADD(HOUR, 7, CreatedAt) AS date) >= @from) AND (@to IS NULL OR CAST(DATEADD(HOUR, 7, CreatedAt) AS date) <= @to)
                GROUP BY PolicyCode, TransactionId)
            SELECT PolicyCode,
                   SUM(CASE WHEN State = 1 THEN 1 ELSE 0 END) AS ReservedUnits, SUM(CASE WHEN State = 2 THEN 1 ELSE 0 END) AS ConfirmedUnits,
                   SUM(CASE WHEN State = 0 THEN 1 ELSE 0 END) AS ReleasedUnits,
                   ISNULL(SUM(CASE WHEN State = 1 THEN Amount END), 0) AS ReservedAmount, ISNULL(SUM(CASE WHEN State = 2 THEN Amount END), 0) AS ConfirmedAmount
            FROM x GROUP BY PolicyCode;
            """, new { projectId, from, to, now })).ToDictionary(s => s.PolicyCode, StringComparer.Ordinal);
        var all = await ledger.UsageAsync(projectId, null, null);
        var policies = await catalog.CurrentAsync(projectId, ct);
        var codes = policies.Select(p => p.PolicyCode).Union(stats.Keys).Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal);
        return codes.Select(code =>
        {
            var p = policies.FirstOrDefault(x => x.PolicyCode == code);
            var s = stats.GetValueOrDefault(code);
            var used = all.GetValueOrDefault(code) ?? new PromotionUsage(0, 0m, 0, 0m);
            return new PromotionUsageRow(code, p?.PolicyName, p?.PolicyType, p?.VersionNo, p?.Status, p?.Effect, p?.Quota, s.ReservedUnits, s.ConfirmedUnits,
                s.ReleasedUnits, s.ReservedAmount, s.ConfirmedAmount,
                p?.Quota?.MaxUnits is { } mu ? Math.Max(0, mu - used.Units) : null, p?.Quota?.MaxAmount is { } ma ? Math.Max(0m, ma - used.Amount) : null);
        }).ToList();
    }
}
