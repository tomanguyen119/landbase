using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Rules.Engine;

public sealed record ExtensionPointDto(string Code, string RuleCode, string OwnerModule, string Category, string Name, string Description,
    IReadOnlyList<ExtensionPointField> Fields, string FailClosedWorkflowCode, string AllowedScopes);

/// <param name="Inputs">Input sets typed by the person (field code → value).</param>
/// <param name="LastN">Also replay the inputs of the last N live evaluations of the point (read-only; 1–50).</param>
public sealed record RuleSimulationRequest(IReadOnlyList<IReadOnlyDictionary<string, object?>>? Inputs, int? LastN, RuleScope? Scope,
    DateOnly? BusinessDate);

public sealed record RuleSimulationCase(string Source, long? SourceEvaluationId, IReadOnlyDictionary<string, object?> Inputs, RuleAction Action,
    string? DecidingRule, bool FailClosed, IReadOnlyList<RuleOutcome> Rules);

public sealed record RuleSimulationResult(long SimulationId, long VersionId, string ExtensionPoint, int VersionNo, string Status, RuleAction Action,
    IReadOnlyList<RuleSimulationCase> Cases);

public sealed record RuleEngineEvaluationDto(long Id, string ExtensionPoint, string Mode, string RuleCode, long? VersionId, int? VersionNo,
    DateOnly BusinessDate, string ScopeJson, string InputsJson, string Action, string ActionJson, string RulesJson, bool FailClosed, string? ErrorCode,
    string? ErrorMessage, string? EntityType, long? EntityId, long? EvaluatedBy, DateTime CreatedAt);

/// <summary>
/// Configuration side of the rule engine (LD-060): the catalogue of extension points, the check of a rule set before it is saved (closed action
/// set, conditions in the formula language, no FORMULA() reference cycle), simulation of a version (any status) on typed inputs or on the last N
/// live evaluations – recorded, because a rule set cannot be submitted or approved without at least one simulation – and the evaluation log.
/// Reuses the business rule permissions: view = core.rule.view; simulate = core.rule.manage or core.rule.approve.
/// </summary>
public sealed class RuleEngineAdministration(IDbSession db, IPermissionChecker permissions, IExtensionPointRegistry points,
    IFormulaConditionEvaluator conditions, RuleEngine engine) : RepositoryBase(db)
{
    public const int MaxCases = 50;

    public IReadOnlyList<ExtensionPointDto> ExtensionPoints()
    {
        permissions.Ensure(PlatformPermissions.RuleView);
        return points.ExtensionPoints.OrderBy(p => p.Code, StringComparer.Ordinal)
            .Select(p => new ExtensionPointDto(p.Code, p.RuleCode, p.OwnerModule, p.Category, p.Name, p.Description, p.Fields, p.FailClosedWorkflowCode,
                p.AllowedScopes)).ToList();
    }

    public ExtensionPointDefinition? PointOfRule(string ruleCode) =>
        ruleCode.StartsWith(Abstractions.ExtensionPoints.RuleCodePrefix, StringComparison.Ordinal)
            ? points.FindExtensionPoint(ruleCode[Abstractions.ExtensionPoints.RuleCodePrefix.Length..]) : null;

    /// <summary>Checks a rule set value before it is saved; throws RULE_SET_INVALID / RULE_CONDITION_INVALID / FORMULA_CYCLE.</summary>
    public async Task<RuleSet> ValidateAsync(ExtensionPointDefinition point, string valueJson, CancellationToken ct = default)
    {
        var set = RuleSet.Parse(valueJson);
        var variables = point.Fields.Select(f => new FormulaConditionVariable(f.Code, f.DataType)).ToList();
        var errors = new Dictionary<string, string[]>();
        string? cycle = null;
        for (var i = 0; i < set.Rules.Count; i++)
        {
            var check = await conditions.CheckAsync(set.Rules[i].When, variables, ct);
            if (check.Ok) continue;
            errors[$"rules[{i}].when"] = check.Errors.Select(e => $"{e.Code} @{e.Position}: {e.Message}").ToArray();
            cycle ??= check.Errors.FirstOrDefault(e => e.Code == "FORMULA_CYCLE")?.Message;
        }
        if (cycle is not null) throw new BusinessRuleException("FORMULA_CYCLE", cycle, errors);
        if (errors.Count > 0) throw new BusinessRuleException("RULE_CONDITION_INVALID", "Điều kiện của quy tắc không hợp lệ.", errors);
        return set;
    }

    /// <summary>Simulates a version (draft, pending, approved…) and records the simulation (core.RuleEngineEvaluation, mode SIMULATION).</summary>
    public async Task<RuleSimulationResult> SimulateVersionAsync(long versionId, RuleSimulationRequest req, CancellationToken ct = default)
    {
        if (!permissions.Has(PlatformPermissions.RuleApprove)) permissions.Ensure(PlatformPermissions.RuleManage);
        var v = await FirstAsync<(long Id, string RuleCode, int VersionNo, string Status, string ValueJson, long? ScopeLegalEntityId, long? ScopeProjectId,
            long? ScopePropertyTypeId, string? ScopeTransactionKind, DateOnly EffectiveFrom)?>("""
            SELECT v.Id, d.RuleCode, v.VersionNo, v.Status, v.ValueJson, v.ScopeLegalEntityId, v.ScopeProjectId, v.ScopePropertyTypeId,
                   v.ScopeTransactionKind, v.EffectiveFrom
            FROM core.BusinessRuleVersion v JOIN core.BusinessRuleDefinition d ON d.Id = v.DefinitionId
            WHERE v.Id = @versionId AND v.IsDeleted = 0;
            """, new { versionId }) ?? throw new NotFoundException("Phiên bản quy tắc", versionId);
        var point = PointOfRule(v.RuleCode)
                    ?? throw new BusinessRuleException("RULE_NOT_EXTENSION_POINT", "Chỉ mô phỏng được bộ quy tắc của điểm mở rộng (BRE.*).");
        var set = RuleSet.Parse(v.ValueJson);
        var lastN = req.LastN ?? 0;
        if (lastN is < 0 or > MaxCases) throw ValidationException.For("lastN", $"Từ 0 đến {MaxCases}.");
        var typed = req.Inputs ?? [];
        if (typed.Count > MaxCases) throw ValidationException.For("inputs", $"Tối đa {MaxCases} bộ dữ liệu.");
        if (typed.Count == 0 && lastN == 0) throw ValidationException.For("inputs", "Nhập ít nhất một bộ dữ liệu mẫu hoặc chọn số giao dịch gần nhất.");

        var scope = req.Scope ?? new RuleScope(v.ScopeLegalEntityId, v.ScopeProjectId, v.ScopePropertyTypeId, v.ScopeTransactionKind);
        var date = req.BusinessDate ?? v.EffectiveFrom;
        var context = new RuleEngineContext(scope, date);
        var sources = typed.Select(i => (Source: "INPUT", SourceId: (long?)null, Inputs: i)).ToList();
        if (lastN > 0)
        {
            var records = await QueryAsync<(long Id, string InputsJson)>("""
                SELECT TOP (@lastN) Id, InputsJson FROM core.RuleEngineEvaluation
                WHERE ExtensionPoint = @Code AND Mode = 'LIVE' ORDER BY Id DESC;
                """, new { lastN, point.Code });
            foreach (var rec in records) sources.Add(("RECORD", rec.Id, FromJson(rec.InputsJson)));
        }

        var cases = new List<RuleSimulationCase>();
        foreach (var (source, sourceId, inputs) in sources)
        {
            var run = await engine.RunAsync(point, set, inputs, context, ct);
            cases.Add(new RuleSimulationCase(source, sourceId, run.Inputs, run.Action, run.DecidingRule, run.FailClosed, run.Rules));
        }
        var strictest = cases.Count == 0 ? RuleAction.Allow : cases.MaxBy(c => c.Action.Severity)!.Action;
        var simulationId = await engine.LogAsync(point, "SIMULATION", v.Id, v.VersionNo, context, cases.Select(c => c.Inputs).ToList(), strictest,
            cases.Select(c => new { c.Source, c.SourceEvaluationId, c.Action, c.DecidingRule, c.FailClosed, c.Rules }).ToList(),
            cases.Any(c => c.FailClosed), null, cases.Count == 0 ? "Không có giao dịch gần nhất để mô phỏng." : null);
        return new RuleSimulationResult(simulationId, v.Id, point.Code, v.VersionNo, v.Status, strictest, cases);
    }

    public async Task<IReadOnlyList<RuleEngineEvaluationDto>> EvaluationsAsync(string? extensionPoint, long? versionId, string? mode, int top = 100)
    {
        permissions.Ensure(PlatformPermissions.RuleView);
        top = Math.Clamp(top, 1, 500);
        return (await QueryAsync<RuleEngineEvaluationDto>("""
            SELECT TOP (@top) Id, ExtensionPoint, Mode, RuleCode, VersionId, VersionNo, BusinessDate, ScopeJson, InputsJson, Action, ActionJson, RulesJson,
                   FailClosed, ErrorCode, ErrorMessage, EntityType, EntityId, EvaluatedBy, CreatedAt
            FROM core.RuleEngineEvaluation
            WHERE (@extensionPoint IS NULL OR ExtensionPoint = @extensionPoint) AND (@versionId IS NULL OR VersionId = @versionId)
              AND (@mode IS NULL OR Mode = @mode)
            ORDER BY Id DESC;
            """, new { top, extensionPoint, versionId, mode })).ToList();
    }

    /// <summary>True when at least one simulation of the version is recorded (gate of submit and approval).</summary>
    internal static string SimulatedSql => "SELECT COUNT(*) FROM core.RuleEngineEvaluation WHERE VersionId = @Id AND Mode = 'SIMULATION'";

    /// <summary>Stored input JSON → values (number → decimal, text, bool, null).</summary>
    public static IReadOnlyDictionary<string, object?> FromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.ValueKind != JsonValueKind.Object ? new Dictionary<string, object?>()
            : doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => Value(p.Value), StringComparer.OrdinalIgnoreCase);
    }

    public static object? Value(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Number => e.TryGetDecimal(out var d) ? d : e.GetDouble(),
        JsonValueKind.String => e.GetString(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => e.GetRawText(),
    };
}
