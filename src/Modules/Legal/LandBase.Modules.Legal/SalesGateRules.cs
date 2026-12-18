using System.Text.Json;
using LandBase.SharedKernel;

namespace LandBase.Modules.Legal;

public sealed record GateRequirement(string GateLevel, string Code, string Name);

/// <summary>A checklist item as the evaluation sees it, with the live state of its linked legal document.</summary>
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
    public static readonly IReadOnlySet<string> CheckStatuses = new HashSet<string>(StringComparer.Ordinal)
        { "PENDING", "SATISFIED", "NOT_APPLICABLE", "REJECTED" };

    public static int Rank(string level)
    {
        for (var i = 0; i < AllLevels.Count; i++) if (AllLevels[i] == level) return i;
        return -1;
    }

    /// <summary>JSON schema of SAL_GATE_REQUIREMENTS: HOLD must list at least one document, or no gate could ever be opened.</summary>
    public const string RequirementsSchemaJson = """{"type":"object","additionalProperties":false,"required":["HOLD"],"properties":{"HOLD":{"$ref":"#/$defs/list","minItems":1},"DEPOSIT":{"$ref":"#/$defs/list"},"CONTRACT":{"$ref":"#/$defs/list"}},"$defs":{"list":{"type":"array","items":{"type":"object","required":["code","name"],"properties":{"code":{"type":"string","minLength":1,"maxLength":50},"name":{"type":"string","minLength":1,"maxLength":300}}}}}}""";

    /// <summary>Parses the value of SAL_GATE_REQUIREMENTS. Codes are unique per level; unknown levels are refused.</summary>
    public static IReadOnlyList<GateRequirement> ParseRequirements(string valueJson)
    {
        using var doc = JsonDocument.Parse(valueJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            throw new BusinessRuleException("LGL_GATE_RULE_INVALID", "Quy tắc SAL_GATE_REQUIREMENTS phải là đối tượng theo cấp cổng.");
        var list = new List<GateRequirement>();
        foreach (var level in doc.RootElement.EnumerateObject())
        {
            if (!CheckLevels.Contains(level.Name) || level.Value.ValueKind != JsonValueKind.Array)
                throw new BusinessRuleException("LGL_GATE_RULE_INVALID", $"Cấp cổng '{level.Name}' không hợp lệ trong SAL_GATE_REQUIREMENTS.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in level.Value.EnumerateArray())
            {
                var code = item.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()!.Trim().ToUpperInvariant() : "";
                var name = item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()!.Trim() : "";
                if (code.Length is 0 or > 50 || name.Length is 0 or > 300 || !seen.Add(code))
                    throw new BusinessRuleException("LGL_GATE_RULE_INVALID", $"Yêu cầu không hợp lệ hoặc trùng mã ở cấp {level.Name}.");
                list.Add(new GateRequirement(level.Name, code, name));
            }
        }
        return list;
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
        foreach (var r in requirements.Where(r => Rank(r.GateLevel) <= target))
        {
            var c = checks.FirstOrDefault(x => x.GateLevel == r.GateLevel && x.RequirementCode == r.Code);
            var reason = ItemProblem(c, today);
            if (reason is not null) gaps.Add(new GateGap(r.GateLevel, r.Code, reason));
        }
        return gaps;
    }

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
