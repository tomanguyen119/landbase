using System.Text.Json;
using LandBase.SharedKernel;

namespace LandBase.Platform.Authorization;

/// <summary>
/// core.RoleAssignment.ScopeJson v1 (05 §3.1). Parsed strictly: unknown keys, an empty scope and "all" combined with anything are refused –
/// there is no "empty scope = everything".
/// </summary>
public sealed record ScopeDocument(bool All, IReadOnlyList<long>? LegalEntityIds, IReadOnlyList<long>? ProjectIds, IReadOnlyList<long>? SubdivisionIds,
    IReadOnlyList<long>? DepartmentIds, IReadOnlyList<string>? SalesChannels, IReadOnlyList<long>? AgencyPartnerIds, bool Own, bool AssignedProjects)
{
    private static readonly HashSet<string> Keys =
        ["v", "all", "legalEntityIds", "projectIds", "subdivisionIds", "departmentIds", "salesChannels", "agencyPartnerIds", "own", "assignedProjects"];
    private static readonly HashSet<string> Channels = ["DIRECT", "AGENCY"];

    /// <summary>Single legal entity / project for the indexed columns ScopeLegalEntityId / ScopeProjectId (05 §3.1).</summary>
    public long? SingleLegalEntityId => LegalEntityIds is [var x] ? x : null;
    public long? SingleProjectId => ProjectIds is [var x] ? x : null;

    /// <summary>
    /// Whether the scope grants its permissions on the whole of a legal entity (or, for null, on every legal entity) – the question asked
    /// when looking for approvers. Deliberately conservative until the Scope Resolver exists (E1): a scope narrowed by any other
    /// dimension (projects, own records, channels, …) does not count, so a project-limited approver is never picked for a company-wide document.
    /// </summary>
    public bool CoversWholeLegalEntity(long? legalEntityId)
    {
        if (All) return true;
        if (legalEntityId is null || LegalEntityIds is null || !LegalEntityIds.Contains(legalEntityId.Value)) return false;
        return ProjectIds is null && SubdivisionIds is null && DepartmentIds is null && SalesChannels is null && AgencyPartnerIds is null
               && !Own && !AssignedProjects;
    }

    public static ScopeDocument Parse(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { throw Invalid("ScopeJson không phải JSON hợp lệ."); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw Invalid("ScopeJson phải là một object.");
            var props = root.EnumerateObject().ToList();
            foreach (var p in props)
                if (!Keys.Contains(p.Name)) throw Invalid($"Khóa phạm vi không hợp lệ: '{p.Name}'.");
            if (props.Select(p => p.Name).Distinct().Count() != props.Count) throw Invalid("Khóa phạm vi bị lặp.");
            if (!root.TryGetProperty("v", out var v) || v.ValueKind != JsonValueKind.Number || v.GetInt32() != 1)
                throw Invalid("Phiên bản phạm vi phải là \"v\": 1.");
            if (props.Count < 2) throw Invalid("Phạm vi rỗng không hợp lệ (không có \"phạm vi rỗng = tất cả\").");

            var all = True(root, "all");
            if (all && props.Count != 2) throw Invalid("\"all\" không được kết hợp với chiều phạm vi khác.");
            return new ScopeDocument(all, Ids(root, "legalEntityIds"), Ids(root, "projectIds"), Ids(root, "subdivisionIds"),
                Ids(root, "departmentIds"), ChannelList(root), Ids(root, "agencyPartnerIds"), True(root, "own"), True(root, "assignedProjects"));
        }
    }

    private static bool True(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var e)) return false;
        if (e.ValueKind != JsonValueKind.True) throw Invalid($"\"{name}\" chỉ nhận giá trị true.");
        return true;
    }

    private static List<long>? Ids(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var e)) return null;
        if (e.ValueKind != JsonValueKind.Array) throw Invalid($"\"{name}\" phải là mảng id.");
        var list = new List<long>();
        foreach (var x in e.EnumerateArray())
        {
            if (x.ValueKind != JsonValueKind.Number || !x.TryGetInt64(out var id) || id < 1) throw Invalid($"\"{name}\" chỉ chứa id nguyên dương.");
            list.Add(id);
        }
        if (list.Count is < 1 or > 500) throw Invalid($"\"{name}\" phải có từ 1 đến 500 phần tử.");
        if (list.Distinct().Count() != list.Count) throw Invalid($"\"{name}\" có phần tử trùng.");
        return list;
    }

    private static List<string>? ChannelList(JsonElement root)
    {
        if (!root.TryGetProperty("salesChannels", out var e)) return null;
        if (e.ValueKind != JsonValueKind.Array) throw Invalid("\"salesChannels\" phải là mảng.");
        var list = e.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()! : "").ToList();
        if (list.Count == 0 || list.Any(c => !Channels.Contains(c)) || list.Distinct().Count() != list.Count)
            throw Invalid("\"salesChannels\" chỉ nhận DIRECT, AGENCY, không trùng.");
        return list;
    }

    private static ValidationException Invalid(string message) => ValidationException.For("scope", message);
}
