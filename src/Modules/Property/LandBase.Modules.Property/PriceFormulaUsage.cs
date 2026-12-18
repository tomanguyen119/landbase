using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Modules.Property;

/// <summary>
/// ADR-094 (BQ-199 / BQ-202): payment methods name price formulas. Uses = APPROVED payment method versions still in force on the date whose
/// PriceFormulaCode is the formula (within the version's scope). A confirmed or retired version of a formula of group PRICE_BY_PAYMENT_METHOD
/// is notified to the sales directors – the holders of prop.paymentplan.approve (who approve payment methods) – since price formulas are
/// confirmed without four-eyes approval (owner's decision 18/12/2026).
/// </summary>
internal sealed class PriceFormulaUsage(IDbSession db, IDataContextAccessor ctx, IPermissionDirectory holders, INotificationSink notifications)
    : RepositoryBase(db), IFormulaUsageSource
{
    public async Task<IReadOnlyList<FormulaUsage>> UsagesAsync(string formulaCode, long? scopeLegalEntityId, long? scopeProjectId, DateOnly from,
        CancellationToken ct = default) =>
        (await QueryAsync<(string PlanCode, int VersionNo, string PlanName, long LegalEntityId, long ProjectId)>("""
            SELECT PlanCode, VersionNo, PlanName, LegalEntityId, ProjectId FROM prop.PaymentPlanTemplate
            WHERE PriceFormulaCode = @formulaCode AND Status = 'APPROVED' AND IsDeleted = 0 AND (EffectiveTo IS NULL OR EffectiveTo >= @from)
              AND (@scopeLegalEntityId IS NULL OR LegalEntityId = @scopeLegalEntityId) AND (@scopeProjectId IS NULL OR ProjectId = @scopeProjectId)
            ORDER BY PlanCode, VersionNo;
            """, new { formulaCode, scopeLegalEntityId, scopeProjectId, from }))
        .Select(x => new FormulaUsage("PAYMENT_METHOD", $"{x.PlanCode} v{x.VersionNo}", $"Phương thức thanh toán {x.PlanName} ({x.PlanCode} v{x.VersionNo})",
            x.LegalEntityId, x.ProjectId)).ToList();

    public async Task OnVersionChangedAsync(FormulaVersionChange c, CancellationToken ct = default)
    {
        if (c.GroupCode != PaymentPlanService.PriceFormulaGroup) return;
        // a tenant-wide formula: the directors of every legal entity of the person confirming it
        var legalEntities = c.ScopeLegalEntityId is { } le ? [le] : ctx.Current.LegalEntityIds;
        var to = new HashSet<long>();
        foreach (var id in legalEntities) to.UnionWith(await holders.UsersHoldingAsync(PropertyPermissions.PaymentPlanApprove, id, null, ct));
        to.Remove(c.ActorUserId);
        if (to.Count == 0) return;
        var title = c.Action == "RETIRED"
            ? $"Công thức giá {c.FormulaCode} v{c.VersionNo} kết thúc hiệu lực từ {c.RetireFrom:dd/MM/yyyy}"
            : $"Công thức giá {c.FormulaCode} v{c.VersionNo} đã được xác nhận, áp dụng từ {c.EffectiveFrom:dd/MM/yyyy}";
        var body = c.Action == "RETIRED"
            ? $"{c.FormulaName}: lý do – {c.Reason}. Báo giá đã phát hành không đổi."
            : $"{c.FormulaName}: công thức giá theo phương thức thanh toán không qua duyệt bốn mắt – kiểm tra giá trên bộ căn mẫu (Mô phỏng). Báo giá đã phát hành không đổi.";
        await notifications.NotifyAsync(to, "FORMULA", title, body, "core.FormulaVersion", c.VersionId, ct);
    }
}
