using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Rules.Engine;

/// <summary>Result of running a rule set on one input set (shared by live evaluation and simulation).</summary>
public sealed record RuleSetRun(RuleAction Action, string? DecidingRule, bool FailClosed, IReadOnlyList<RuleOutcome> Rules,
    IReadOnlyDictionary<string, object?> Inputs);

/// <summary>
/// <see cref="IRuleEngine"/> (LD-060, ADR-123). Resolves the rule set of the extension point with the business rule resolver (APPROVED, effective
/// on the business date, most specific scope), evaluates every rule's condition with the formula language, combines the actions (strictest
/// wins; ties by Priority) and appends one row to core.RuleEngineEvaluation. Fail-closed: a rule that cannot be evaluated yields
/// REQUIRE_APPROVAL(point's fail-closed workflow), and so does a rule set that cannot be resolved or parsed – never ALLOW.
/// A point without any approved rule set adds nothing (ALLOW): the core rules of the calling module still apply.
/// </summary>
public sealed class RuleEngine(IDbSession db, IDataContextAccessor ctx, IExtensionPointRegistry points, IBusinessRules rules,
    IFormulaConditionEvaluator conditions, IClock clock) : RepositoryBase(db), IRuleEngine
{
    private static readonly AsyncLocal<bool> Evaluating = new();
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<RuleDecision> EvaluateAsync(string extensionPoint, IReadOnlyDictionary<string, object?> inputs, RuleEngineContext context,
        CancellationToken ct = default)
    {
        var point = points.FindExtensionPoint(extensionPoint)
                    ?? throw new InvalidOperationException($"Extension point '{extensionPoint}' is not registered.");
        ResolvedRule? resolved = null;
        RuleDecision decision;
        IReadOnlyDictionary<string, object?> logged = Normalize(point, inputs, context, out _);
        if (Evaluating.Value)
            decision = FailClosed(point, null, "RULE_ENGINE_REENTRANT", "Hành động của quy tắc không được gọi lại bộ máy quy tắc.");
        else
        {
            Evaluating.Value = true;
            try
            {
                resolved = await rules.ResolveAsync(point.RuleCode, context.Scope, context.BusinessDate, ct);
                if (resolved is null)
                    decision = new RuleDecision(point.Code, RuleAction.Allow, null, null, null, false, null, null, []);
                else
                {
                    var run = await RunAsync(point, RuleSet.Parse(resolved.ValueJson), inputs, context, ct);
                    logged = run.Inputs;
                    decision = new RuleDecision(point.Code, run.Action, run.DecidingRule, resolved.VersionId, resolved.VersionNo, run.FailClosed,
                        null, null, run.Rules);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                decision = FailClosed(point, resolved, e is AppException d ? d.Code : "RULE_ENGINE_ERROR", e.Message);
            }
            finally { Evaluating.Value = false; }
        }
        var id = await LogAsync(point, "LIVE", decision.VersionId, decision.VersionNo, context, logged, decision.Action, decision.Rules,
            decision.FailClosed, decision.ErrorCode, decision.ErrorMessage);
        return decision with { EvaluationId = id };
    }

    /// <summary>Runs a parsed rule set (no resolution, no log). Errors of one rule fail closed for that rule only; a missing required input fails
    /// the whole set closed.</summary>
    internal async Task<RuleSetRun> RunAsync(ExtensionPointDefinition point, RuleSet set, IReadOnlyDictionary<string, object?> inputs,
        RuleEngineContext context, CancellationToken ct)
    {
        var values = Normalize(point, inputs, context, out var missing);
        if (missing.Count > 0)
        {
            var msg = $"Thiếu dữ liệu bắt buộc của điểm mở rộng: {string.Join(", ", missing)}.";
            var outcomes = set.Rules.Select(r => new RuleOutcome(r.Code, r.Name, r.Priority, null, FailAction(point, msg), "RULE_INPUT_MISSING", msg)).ToList();
            var (a, d) = RuleCombiner.Combine(outcomes);
            return new RuleSetRun(a, d?.RuleCode, true, outcomes, values);
        }
        var variables = point.Fields.Select(f => new FormulaConditionVariable(f.Code, f.DataType)).ToList();
        var results = new List<RuleOutcome>();
        foreach (var rule in set.Rules.OrderByDescending(r => r.Priority).ThenBy(r => r.Code, StringComparer.Ordinal))
        {
            try
            {
                var r = await conditions.EvaluateAsync(rule.When, variables, values, context.BusinessDate, context.Scope.LegalEntityId,
                    context.Scope.ProjectId, ct);
                results.Add(new RuleOutcome(rule.Code, rule.Name, rule.Priority, r.Value, r.Value ? rule.Then : rule.Else ?? RuleAction.Allow));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                var code = e is AppException d ? d.Code : "RULE_ENGINE_ERROR";
                var msg = $"Không đánh giá được quy tắc {rule.Code}: {e.Message}";
                results.Add(new RuleOutcome(rule.Code, rule.Name, rule.Priority, null, FailAction(point, msg), code, msg));
            }
        }
        var (action, decisive) = RuleCombiner.Combine(results);
        return new RuleSetRun(action, decisive?.RuleCode, results.Any(r => r.ErrorCode is not null), results, values);
    }

    private static RuleAction FailAction(ExtensionPointDefinition point, string message) =>
        RuleAction.RequireApproval(point.FailClosedWorkflowCode, message);

    private static RuleDecision FailClosed(ExtensionPointDefinition point, ResolvedRule? r, string code, string message) =>
        new(point.Code, FailAction(point, message), null, r?.VersionId, r?.VersionNo, true, code, message, []);

    /// <summary>Declared fields only (case-insensitive), OCCURRED_AT defaulted to the context / now; reports required fields without value.</summary>
    internal Dictionary<string, object?> Normalize(ExtensionPointDefinition point, IReadOnlyDictionary<string, object?> inputs, RuleEngineContext context,
        out List<string> missing)
    {
        var given = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in inputs) given[k.Trim()] = v;
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        missing = [];
        foreach (var f in point.Fields)
        {
            given.TryGetValue(f.Code, out var v);
            if (v is null && f.Code == ExtensionPoints.OccurredAt)
                v = context.OccurredAt ?? new DateTimeOffset(DateTime.SpecifyKind(clock.UtcNow, DateTimeKind.Utc));
            if (v is null && f.Required) missing.Add(f.Code);
            values[f.Code] = v;
        }
        return values;
    }

    internal async Task<long> LogAsync(ExtensionPointDefinition point, string mode, long? versionId, int? versionNo, RuleEngineContext context,
        object inputs, RuleAction action, object rulesResult, bool failClosed, string? errorCode, string? errorMessage)
    {
        var c = ctx.Current;
        if (c.TenantId is null) throw new UnauthorizedException();
        return await ScalarAsync<long>("""
            INSERT core.RuleEngineEvaluation (TenantId, ExtensionPoint, Mode, RuleCode, VersionId, VersionNo, BusinessDate, ScopeJson, InputsJson, Action,
                ActionJson, RulesJson, FailClosed, ErrorCode, ErrorMessage, EntityType, EntityId, EvaluatedBy)
            OUTPUT inserted.Id
            VALUES (@TenantId, @Point, @Mode, @RuleCode, @VersionId, @VersionNo, @BusinessDate, @ScopeJson, @InputsJson, @Action, @ActionJson, @RulesJson,
                @FailClosed, @ErrorCode, @ErrorMessage, @EntityType, @EntityId, @UserId);
            """, new
        {
            c.TenantId, Point = point.Code, Mode = mode, point.RuleCode, VersionId = versionId, VersionNo = versionNo, context.BusinessDate,
            ScopeJson = JsonSerializer.Serialize(context.Scope, Json), InputsJson = JsonSerializer.Serialize(inputs, Json), Action = action.Type,
            ActionJson = JsonSerializer.Serialize(action, Json), RulesJson = JsonSerializer.Serialize(rulesResult, Json), FailClosed = failClosed,
            ErrorCode = Cut(errorCode, 100), ErrorMessage = Cut(errorMessage, 2000), context.EntityType, context.EntityId, c.UserId,
        });
    }

    private static string? Cut(string? s, int n) => s is null ? null : s.Length <= n ? s : s[..n];
}
