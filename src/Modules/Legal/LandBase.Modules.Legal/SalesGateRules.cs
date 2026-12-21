using System.Text.Json;
using LandBase.SharedKernel;

namespace LandBase.Modules.Legal;

/// <summary>
/// One checklist item of SAL_GATE_REQUIREMENTS (ADR-115). <paramref name="Kind"/>: LEGAL_MANDATORY (a condition of law/licence – default when the
/// rule omits it, fail-closed) or INTERNAL (a step of the company's own process). A LEGAL_MANDATORY item can be marked NOT_APPLICABLE only when
/// the rule itself says so (<paramref name="AllowNotApplicable"/>); otherwise only a verified, unexpired document satisfies it.
/// <paramref name="ProjectTypes"/>: empty = every project; otherwise the item applies only to projects of these types (prj.Project.ProjectType).
/// </summary>
public sealed record GateRequirement(string GateLevel, string Code, string Name, string Kind = SalesGateRules.KindLegalMandatory,
    bool AllowNotApplicable = false, IReadOnlyList<string>? ProjectTypes = null)
{
    public bool IsMandatory => Kind == SalesGateRules.KindLegalMandatory;
    public bool NotApplicableAllowed => !IsMandatory || AllowNotApplicable;
    public bool AppliesTo(string? projectType) => ProjectTypes is not { Count: > 0 } || (projectType is not null && ProjectTypes.Contains(projectType));
}

/// <summary>A checklist item as the evaluation sees it, with the live state of its linked legal document.</summary>
/// <summary>
/// The parsed checklist, plus the gate levels the rule declares (ADR-115). A level the rule does not mention is NOT ready: an unconfigured level
/// never opens by default (fail-closed, like an unconfigured rule). An explicitly empty list (e.g. "CONTRACT": []) means "nothing more than the
/// levels below" – a conscious decision of the person who approved the rule.
/// </summary>
public sealed class GateRequirementList(IEnumerable<GateRequirement> items, IEnumerable<string> declaredLevels) : List<GateRequirement>(items)
{
    public IReadOnlySet<string> DeclaredLevels { get; } = new HashSet<string>(declaredLevels, StringComparer.Ordinal);
}

public sealed record GateCheckState(long Id, string GateLevel, string RequirementCode, string Status, long? LegalDocumentId, long? PreparedBy,
    long? ConfirmedBy, string? DocumentStatus, DateOnly? DocumentExpiryDate);

public sealed record GateGap(string GateLevel, string RequirementCode, string Reason);

/// <summary>
/// The sales-gate checklist rules (02 §4, 03 §2.1 P-A). Pure: the same evaluation runs when a decision is submitted and again when it is
/// approved – an approval applies only if nothing changed in between (LGL_GATE_SNAPSHOT_STALE).
/// </summary>
public static class SalesGateRules
{
    /// <summary>Gate levels that carry a checklist, in order; opening to one level needs every item of it and of the levels below.</summary>
    public static readonly IReadOnlyList<string> CheckLevels = ["HOLD", "DEPOSIT", "CONTRACT"];
    public static readonly IReadOnlyList<string> AllLevels = ["CLOSED", "HOLD", "DEPOSIT", "CONTRACT"];
    public const string KindLegalMandatory = "LEGAL_MANDATORY";
    public const string KindInternal = "INTERNAL";
    public static readonly IReadOnlySet<string> Kinds = new HashSet<string>(StringComparer.Ordinal) { KindLegalMandatory, KindInternal };

    public static readonly IReadOnlySet<string> CheckStatuses = new HashSet<string>(StringComparer.Ordinal)
        { "PENDING", "SATISFIED", "NOT_APPLICABLE", "REJECTED" };

    public static int Rank(string level)
    {
        for (var i = 0; i < AllLevels.Count; i++) if (AllLevels[i] == level) return i;
        return -1;
    }

    /// <summary>JSON schema of SAL_GATE_REQUIREMENTS: HOLD must list at least one document, or no gate could ever be opened.</summary>
    public const string RequirementsSchemaJson = """{"type":"object","additionalProperties":false,"required":["HOLD"],"properties":{"HOLD":{"$ref":"#/$defs/list","minItems":1},"DEPOSIT":{"$ref":"#/$defs/list"},"CONTRACT":{"$ref":"#/$defs/list"}},"$defs":{"list":{"type":"array","items":{"type":"object","required":["code","name"],"properties":{"code":{"type":"string","minLength":1,"maxLength":50},"name":{"type":"string","minLength":1,"maxLength":300},"kind":{"enum":["LEGAL_MANDATORY","INTERNAL"]},"allowNotApplicable":{"type":"boolean"},"projectTypes":{"type":"array","items":{"type":"string","minLength":1,"maxLength":50}}}}}}}""";

    /// <summary>Parses the value of SAL_GATE_REQUIREMENTS. Codes are unique per level; unknown levels are refused.</summary>
    public static IReadOnlyList<GateRequirement> ParseRequirements(string valueJson)
    {
        using var doc = JsonDocument.Parse(valueJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            throw new BusinessRuleException("LGL_GATE_RULE_INVALID", "Quy tắc SAL_GATE_REQUIREMENTS phải là đối tượng theo cấp cổng.");
        var list = new List<GateRequirement>();
        var declared = new List<string>();
        foreach (var level in doc.RootElement.EnumerateObject())
        {
            if (!CheckLevels.Contains(level.Name) || level.Value.ValueKind != JsonValueKind.Array)
                throw new BusinessRuleException("LGL_GATE_RULE_INVALID", $"Cấp cổng '{level.Name}' không hợp lệ trong SAL_GATE_REQUIREMENTS.");
            declared.Add(level.Name);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in level.Value.EnumerateArray())
            {
                var code = item.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()!.Trim().ToUpperInvariant() : "";
                var name = item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()!.Trim() : "";
                if (code.Length is 0 or > 50 || name.Length is 0 or > 300 || !seen.Add(code))
                    throw new BusinessRuleException("LGL_GATE_RULE_INVALID", $"Yêu cầu không hợp lệ hoặc trùng mã ở cấp {level.Name}.");
                // ADR-115: absent kind = LEGAL_MANDATORY (fail-closed); an unknown kind is refused rather than guessed.
                var kind = item.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString()!.Trim().ToUpperInvariant() : KindLegalMandatory;
                if (!Kinds.Contains(kind))
                    throw new BusinessRuleException("LGL_GATE_RULE_INVALID", $"Loại yêu cầu '{kind}' không hợp lệ (LEGAL_MANDATORY hoặc INTERNAL).");
                var allowNa = item.TryGetProperty("allowNotApplicable", out var a) && a.ValueKind == JsonValueKind.True;
                var types = item.TryGetProperty("projectTypes", out var pt) && pt.ValueKind == JsonValueKind.Array
                    ? pt.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim().ToUpperInvariant())
                        .Where(x => x.Length > 0).Distinct().ToList()
                    : [];
                list.Add(new GateRequirement(level.Name, code, name, kind, allowNa, types));
            }
        }
        return new GateRequirementList(list, declared);
    }

    /// <summary>
    /// What is missing to open the gate to <paramref name="targetLevel"/>: every requirement of that level and below must have a checklist
    /// item that is SATISFIED (with a VERIFIED, unexpired document) or NOT_APPLICABLE, and confirmed by a second person.
    /// </summary>
    public static IReadOnlyList<GateGap> Gaps(string targetLevel, IReadOnlyList<GateRequirement> requirements, IReadOnlyList<GateCheckState> checks,
        DateOnly today)
    {
        var gaps = new List<GateGap>();
        var target = Rank(targetLevel);
        var declared = DeclaredLevels(requirements);
        foreach (var level in CheckLevels.Where(l => Rank(l) <= target && !declared.Contains(l)))
            gaps.Add(new GateGap(level, "*", "LEVEL_NOT_CONFIGURED"));
        foreach (var r in requirements.Where(r => Rank(r.GateLevel) <= target))
        {
            var c = checks.FirstOrDefault(x => x.GateLevel == r.GateLevel && x.RequirementCode == r.Code);
            var reason = ItemProblem(c, r, today);
            if (reason is not null) gaps.Add(new GateGap(r.GateLevel, r.Code, reason));
        }
        return gaps;
    }

    /// <summary>
    /// As <see cref="ItemProblem(GateCheckState?, DateOnly)"/>, plus the requirement's kind: NOT_APPLICABLE on a LEGAL_MANDATORY item that the
    /// rule does not allow to be waived never counts (MANDATORY_NOT_APPLICABLE) – a legal condition is met by a document, not by a note.
    /// </summary>
    public static string? ItemProblem(GateCheckState? c, GateRequirement? requirement, DateOnly today)
    {
        if (c is { Status: "NOT_APPLICABLE" } && requirement is { NotApplicableAllowed: false }) return "MANDATORY_NOT_APPLICABLE";
        return ItemProblem(c, today);
    }

    /// <summary>Requirements that apply to a project of the given type (items without projectTypes apply to every project).</summary>
    public static IReadOnlyList<GateRequirement> Applicable(IReadOnlyList<GateRequirement> requirements, string? projectType) =>
        new GateRequirementList(requirements.Where(r => r.AppliesTo(projectType)), DeclaredLevels(requirements));

    /// <summary>Levels the rule declares; for a plain list (not parsed from a rule), the levels that have at least one item.</summary>
    public static IReadOnlySet<string> DeclaredLevels(IReadOnlyList<GateRequirement> requirements) =>
        requirements is GateRequirementList l ? l.DeclaredLevels : requirements.Select(r => r.GateLevel).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The level a subdivision may actually sell at today: the stored level (opened by an approved decision) capped by the level whose checklist
    /// is still complete. A gate opened on documents that have since expired or been revoked is not eligible above what remains valid.
    /// </summary>
    public static string EffectiveLevel(string storedLevel, string readyLevel) =>
        Rank(storedLevel) <= Rank(readyLevel) ? storedLevel : readyLevel;

    /// <summary>Null when the item counts towards opening the gate; otherwise the reason code.</summary>
    public static string? ItemProblem(GateCheckState? c, DateOnly today)
    {
        if (c is null) return "MISSING";
        if (c.Status is "PENDING") return "PENDING";
        if (c.Status is "REJECTED") return "REJECTED";
        if (c.Status == "SATISFIED")
        {
            if (c.LegalDocumentId is null) return "NO_DOCUMENT";
            if (c.DocumentStatus != "VERIFIED") return "DOCUMENT_NOT_VERIFIED";
            if (c.DocumentExpiryDate is { } e && e < today) return "DOCUMENT_EXPIRED";
        }
        if (c.ConfirmedBy is null) return "NOT_CONFIRMED";
        return null;
    }

    /// <summary>Highest level whose checklist (cumulative) is complete; CLOSED when even HOLD is not.</summary>
    public static string ReadyLevel(IReadOnlyList<GateRequirement> requirements, IReadOnlyList<GateCheckState> checks, DateOnly today)
    {
        var ready = "CLOSED";
        foreach (var level in CheckLevels)
        {
            if (Gaps(level, requirements, checks, today).Count > 0) break;
            ready = level;
        }
        return ready;
    }

    /// <summary>
    /// The evidence an opening decision rests on, in a canonical form: the items of the levels up to the target, ordered, with their state and
    /// their document's state. Compared byte for byte when the decision is approved.
    /// </summary>
    public static string Snapshot(string targetLevel, IReadOnlyList<GateRequirement> requirements, IReadOnlyList<GateCheckState> checks)
    {
        var target = Rank(targetLevel);
        var items = requirements.Where(r => Rank(r.GateLevel) <= target)
            .OrderBy(r => Rank(r.GateLevel)).ThenBy(r => r.Code, StringComparer.Ordinal)
            .Select(r =>
            {
                var c = checks.FirstOrDefault(x => x.GateLevel == r.GateLevel && x.RequirementCode == r.Code);
                return new
                {
                    level = r.GateLevel, code = r.Code, checkId = c?.Id, status = c?.Status, legalDocumentId = c?.LegalDocumentId,
                    documentStatus = c?.DocumentStatus, documentExpiryDate = c?.DocumentExpiryDate?.ToString("yyyy-MM-dd"),
                    preparedBy = c?.PreparedBy, confirmedBy = c?.ConfirmedBy,
                };
            });
        return JsonSerializer.Serialize(new { v = 1, targetLevel, items });
    }
}
