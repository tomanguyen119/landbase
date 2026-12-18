using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Property;

/// <summary>
/// Contract schedules (03 §2.6.1–2.6.2) with <see cref="PaymentScheduleCalculator"/>: the payment plan of the accepted quotation (approved, or approved
/// then retired – the contract keeps what the customer accepted), rounding and caps effective on the signing date, the deposits paid deducted from
/// the principal installments in sequence (the caller has checked SAL_DEPOSIT_OFFSET). Each installment carries the due term in words of the
/// method version, and the schedule the method's name and late-penalty policy (ADR-089). Pure read.
/// </summary>
internal sealed class ContractScheduling(IDbSession db, IBusinessRules rules) : RepositoryBase(db), IContractScheduling
{
    public async Task<ContractSchedule> ScheduleAsync(ContractScheduleRequest r, CancellationToken ct = default)
    {
        var plan = await FirstAsync<(long Id, long ProjectId, string Status, string PlanName, long? PenaltyPolicyId)>(
            "SELECT Id, ProjectId, Status, PlanName, PenaltyPolicyId FROM prop.PaymentPlanTemplate WHERE Id = @PaymentPlanTemplateId AND IsDeleted = 0;",
            new { r.PaymentPlanTemplateId });
        if (plan == default || plan.ProjectId != r.ProjectId || plan.Status is not ("APPROVED" or "RETIRED"))
            throw new BusinessRuleException("SAL_PAYMENT_PLAN_NOT_AVAILABLE", "Phương thức thanh toán của báo giá không thuộc dự án hoặc chưa từng được duyệt.");
        var used = new List<ResolvedRule>();
        async Task<ResolvedRule> Rule(string code, RuleScope scope)
        {
            var rule = await rules.RequireAsync(code, scope, r.SignDate, ct);
            used.Add(rule);
            return rule;
        }
        var rounding = PriceCalculator.ParseRounding((await Rule(RulePricer.RoundingRuleCode, new RuleScope(r.LegalEntityId))).ValueJson);
        var caps = PaymentScheduleCalculator.ParseCaps((await Rule(PaymentPlanService.CapsRuleCode, new RuleScope(r.LegalEntityId, r.ProjectId))).ValueJson);
        var lines = (await QueryAsync<PlanLine>("""
            SELECT SeqNo, LineName, TriggerType, DaysOffset, FixedDate, MilestoneCode, BasisType, Pct, Amount, Component, GraceDays, DueTermText
            FROM prop.PaymentPlanTemplateLine WHERE TemplateId = @Id ORDER BY SeqNo;
            """, new { plan.Id })).ToList();
        PaymentScheduleCalculator.Validate(lines);
        var items = PaymentScheduleCalculator.Generate(lines, r.NetPriceExVat, r.VatAmount, r.MaintenanceFee, r.DepositsPaid, r.SignDate, rounding);
        var check = PaymentScheduleCalculator.CheckCaps(items, caps, r.NetPriceExVat, r.VatAmount, r.DepositsPaid);
        var grace = lines.ToDictionary(l => l.SeqNo, l => l.GraceDays);
        return new ContractSchedule(
            items.Select(i => new ContractInstallment(i.SeqNo, i.LineName, i.TriggerType, i.Component, i.MilestoneCode, i.PrincipalExVat, i.Vat, i.AmountDue,
                i.DueDate, grace[i.SeqNo], i.CoveredByDeposit, i.DueTermText)).ToList(),
            check.Basis, check.BasisAmount, check.Limits.Select(l => new QuoteCapLimit(l.Code, l.Amount, l.Limit, l.Pct, l.MaxPct, l.Passed)).ToList(),
            used.Select(u => new QuoteRuleVersion(u.RuleCode, u.VersionId, u.VersionNo)).ToList(), plan.PlanName, plan.PenaltyPolicyId);
    }

    public async Task<PaymentLegalCaps> LegalCapsAsync(long legalEntityId, long projectId, DateOnly asOf, CancellationToken ct = default)
    {
        var rule = await rules.RequireAsync(PaymentPlanService.CapsRuleCode, new RuleScope(legalEntityId, projectId), asOf, ct);
        var c = PaymentScheduleCalculator.ParseCaps(rule.ValueJson);
        return new PaymentLegalCaps(rule.RuleCode, rule.VersionId, rule.VersionNo, rule.EffectiveFrom, c.Basis, c.FirstPaymentMaxPct, c.BeforeHandoverMaxPct,
            c.BeforeCertificateMaxPct, c.DepositCountsInFirst, c.MaintenanceFeeExcluded, c.DepositMaxPct, c.ForeignInvestedBeforeHandoverMaxPct,
            c.LegalReference ?? rule.LegalReference);
    }
}
