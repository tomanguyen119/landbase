using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Sales;

/// <summary>
/// M09 at the Business Rule Engine (LD-060, ADR-124): the three sales extension points are asked here, always AFTER the core checks of the
/// calling service (sales gate, unit status, SAL_HOLD_POLICY / SAL_DEPOSIT_POLICY / SAL_DISCOUNT_APPROVAL, legal caps) – a configured rule set
/// only adds WARN / REQUIRE_APPROVAL / BLOCK on top, it never relaxes a core rule. No rule set configured = ALLOW (today's behaviour).
/// <list type="bullet">
/// <item>BLOCK → <see cref="BusinessRuleException"/> with the rule's code, before anything is written (the evaluation log row stays).</item>
/// <item>REQUIRE_APPROVAL (also fail-closed) → the caller's existing approval: hold → workflow SAL_HOLD (ApprovalStatus PENDING); discount →
/// workflow QUOTATION_DISCOUNT (PENDING_APPROVAL); deposit → no approval exists for deposits: refused with SAL_DEPOSIT_APPROVAL_REQUIRED
/// (OI-24). Never ALLOW.</item>
/// <item>WARN → proceeds; the warning goes to the document's audit log (action RULE_ENGINE).</item>
/// </list>
/// Field values (LD-060 catalogue): PRICE = giá niêm yết chưa VAT of the price line (the same meaning at every point, before any discount);
/// AMOUNT_PCT_OF_PRICE = AMOUNT / PRICE × 100; OCCURRED_AT = the server time of the operation.
/// </summary>
public sealed class SalesRuleGate(IRuleEngine engine, IProjectDirectory projects, IQuotationPricing pricing, IAuditLog audit, IClock clock)
{
    public const string HoldCreate = "SAL.HOLD.CREATE";
    public const string DepositCreate = "SAL.DEPOSIT.CREATE";
    public const string DiscountApply = "SAL.DISCOUNT.APPLY";

    /// <summary>Audit action written on the document when a configured rule set took part (any action) or the engine failed closed.</summary>
    public const string AuditAction = "RULE_ENGINE";

    /// <summary>Refusal of a deposit the rule engine sends to approval: deposits have no approval workflow (OI-24).</summary>
    public const string DepositApprovalRequired = "SAL_DEPOSIT_APPROVAL_REQUIRED";

    /// <summary>Common inputs of a unit: project code, property type code, list price, and the scope (legal entity, project, property type).</summary>
    public async Task<UnitFacts> UnitAsync(long legalEntityId, long projectId, long propertyId, CancellationToken ct)
    {
        var project = await projects.GetProjectAsync(projectId, ct);
        var facts = await pricing.RuleFactsAsync(propertyId, ct);
        return new UnitFacts(new RuleScope(legalEntityId, projectId, facts?.PropertyTypeId), project?.ProjectCode, facts?.PropertyTypeCode,
            facts?.ListPriceExVat);
    }

    /// <summary>Asks the engine; BLOCK is thrown here (nothing written by the caller). Other actions are returned for the caller to apply.</summary>
    public async Task<RuleDecision> EvaluateAsync(string point, UnitFacts unit, Dictionary<string, object?> inputs, string? entityType, long? entityId,
        CancellationToken ct)
    {
        inputs["PROJECT_CODE"] = unit.ProjectCode;
        inputs["PROPERTY_TYPE_CODE"] = unit.PropertyTypeCode;
        inputs.TryAdd("PRICE", unit.ListPriceExVat);
        var now = DateTime.SpecifyKind(clock.UtcNow, DateTimeKind.Utc);
        var decision = await engine.EvaluateAsync(point, inputs,
            new RuleEngineContext(unit.Scope, clock.ToBusinessDate(now), new DateTimeOffset(now), entityType, entityId), ct);
        if (decision.Action.Type == RuleActionTypes.Block)
            throw new BusinessRuleException(decision.Action.Code ?? "SAL_RULE_BLOCKED", decision.Action.Message ?? "Quy tắc nghiệp vụ của doanh nghiệp chặn thao tác này.",
                Details(decision));
        if (decision.Action.Type is not (RuleActionTypes.Allow or RuleActionTypes.Warn or RuleActionTypes.RequireApproval))
            throw new InvalidOperationException($"Unknown rule action {decision.Action.Type}.");   // never treated as ALLOW
        return decision;
    }

    public static bool RequiresApproval(RuleDecision d) => d.Action.Type == RuleActionTypes.RequireApproval;

    /// <summary>Deposit: REQUIRE_APPROVAL (configured or fail-closed) is refused – there is no deposit approval to send it to (OI-24).</summary>
    public static void EnsureNoDepositApproval(RuleDecision d)
    {
        if (!RequiresApproval(d)) return;
        var why = d.FailClosed
            ? "Không đánh giá được quy tắc đặt cọc của doanh nghiệp (an toàn: coi như cần duyệt)"
            : d.Action.Message ?? "Quy tắc đặt cọc của doanh nghiệp yêu cầu duyệt";
        throw new BusinessRuleException(DepositApprovalRequired,
            $"{why.TrimEnd('.')}. Hệ thống chưa có quy trình duyệt phiếu đặt cọc nên không lập được phiếu – liên hệ quản trị để điều chỉnh bộ quy tắc.",
            Details(d));
    }

    /// <summary>The decision on the document's audit log (in the caller's database transaction), when a rule set took part or the engine failed.</summary>
    public Task RecordAsync(RuleDecision d, string entity, long entityId, long legalEntityId, CancellationToken ct, string? appliedAs = null)
    {
        if (d.VersionId is null && !d.FailClosed && d.Action.Type == RuleActionTypes.Allow) return Task.CompletedTask;
        return audit.WriteAsync(AuditAction, entity, entityId, after: new
        {
            extensionPoint = d.ExtensionPoint, action = d.Action.Type, code = d.Action.Code, message = d.Action.Message,
            workflowCode = d.Action.WorkflowCode, decidingRule = d.DecidingRule,
            ruleVersionId = d.VersionId, ruleVersionNo = d.VersionNo, failClosed = d.FailClosed, errorCode = d.ErrorCode, evaluationId = d.EvaluationId, appliedAs,
        }, legalEntityId: legalEntityId, ct: ct);
    }

    private static Dictionary<string, string[]> Details(RuleDecision d)
    {
        var x = new Dictionary<string, string[]> { ["extensionPoint"] = [d.ExtensionPoint] };
        if (d.DecidingRule is { } r) x["rule"] = [r];
        if (d.EvaluationId is { } e) x["evaluationId"] = [e.ToString(System.Globalization.CultureInfo.InvariantCulture)];
        if (d.FailClosed) x["failClosed"] = ["true"];
        return x;
    }

    public static decimal? PctOf(decimal amount, decimal? price) => price is > 0 ? Math.Round(amount / price.Value * 100m, 4, MidpointRounding.AwayFromZero) : null;
}

public sealed record UnitFacts(RuleScope Scope, string? ProjectCode, string? PropertyTypeCode, decimal? ListPriceExVat);
