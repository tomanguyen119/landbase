using System.Text.Json;
using LandBase.Modules.Crm.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Crm;

/// <summary>
/// The approved CRM_CONSENT_PURPOSES value (BQ-31): which purposes exist, the policy version a consent must name, and for which actions a
/// purpose is required ("CUSTOMER_CREATE", "LEAD_CONVERT", "TRANSACTION_CREATE" of M09). Which purposes a developer must collect is a legal decision of the tenant –
/// the system only enforces what was approved and never assumes a purpose.
/// </summary>
internal sealed record ConsentPolicy(string PolicyVersion, IReadOnlyList<ConsentPurpose> Purposes, ResolvedRule Rule)
{
    public const string ActionCustomerCreate = ConsentActions.CustomerCreate;
    public const string ActionLeadConvert = ConsentActions.LeadConvert;

    public static async Task<ConsentPolicy> RequireAsync(IBusinessRules rules, long legalEntityId, DateOnly date, CancellationToken ct)
    {
        var rule = await rules.RequireAsync(CrmRules.ConsentPurposes, new RuleScope(legalEntityId), date, ct);
        using var doc = JsonDocument.Parse(rule.ValueJson);
        var root = doc.RootElement;
        var version = root.GetProperty("policyVersion").GetString()!;
        var purposes = root.GetProperty("purposes").EnumerateArray().Select(p => new ConsentPurpose(p.GetProperty("code").GetString()!,
            p.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
            p.TryGetProperty("requiredFor", out var r) ? r.EnumerateArray().Select(x => x.GetString()!).ToArray() : [])).ToList();
        return new ConsentPolicy(version, purposes, rule);
    }

    /// <summary>Code → name of the approved purposes, or null when the rule has no approved version (display only, never a decision).</summary>
    public static async Task<IReadOnlyDictionary<string, string>?> TryNamesAsync(IBusinessRules rules, long legalEntityId, DateOnly date, CancellationToken ct)
    {
        var rule = await rules.ResolveAsync(CrmRules.ConsentPurposes, new RuleScope(legalEntityId), date, ct);
        if (rule is null) return null;
        using var doc = JsonDocument.Parse(rule.ValueJson);
        var names = new Dictionary<string, string>();
        if (doc.RootElement.TryGetProperty("purposes", out var purposes) && purposes.ValueKind == JsonValueKind.Array)
            foreach (var p in purposes.EnumerateArray())
                if (p.TryGetProperty("code", out var c) && c.GetString() is { } code && p.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name)
                    names[code] = name;
        return names;
    }

    public ConsentPurpose Purpose(string code, string field) =>
        Purposes.FirstOrDefault(p => p.Code == code)
        ?? throw ValidationException.For(field, $"Mục đích '{code}' không có trong {CrmRules.ConsentPurposes} đã duyệt.");

    public void RequireVersion(string version, string field)
    {
        if (version != PolicyVersion) throw ValidationException.For(field, $"Phiên bản chính sách hiện hành là '{PolicyVersion}'.");
    }

    /// <summary>Purposes required for the action that are not among the granted ones → 422 CRM_CONSENT_REQUIRED.</summary>
    public void RequireGranted(string action, IEnumerable<string> grantedPurposes)
    {
        var granted = grantedPurposes.ToHashSet();
        var missing = Purposes.Where(p => p.RequiredFor.Contains(action) && !granted.Contains(p.Code)).Select(p => p.Code).ToArray();
        if (missing.Length > 0)
            throw new BusinessRuleException("CRM_CONSENT_REQUIRED", "Thiếu đồng ý xử lý dữ liệu cá nhân cho mục đích bắt buộc.",
                new Dictionary<string, string[]> { ["purposes"] = missing });
    }

    public const string ValueSchema = """{"type":"object","required":["policyVersion","purposes"],"properties":{"policyVersion":{"type":"string","minLength":1,"maxLength":20},"purposes":{"type":"array","minItems":1,"items":{"type":"object","required":["code","name"],"properties":{"code":{"type":"string","pattern":"^[A-Z0-9][A-Z0-9_.-]{0,49}$"},"name":{"type":"string","minLength":1},"requiredFor":{"type":"array","items":{"enum":["CUSTOMER_CREATE","LEAD_CONVERT","TRANSACTION_CREATE","PAYMENT_REMINDER","BIRTHDAY_GREETING","HANDOVER_REMINDER","AUTOMATION_SERVICE","AUTOMATION_MARKETING"]}}}}}}}""";
}

internal sealed record ConsentPurpose(string Code, string Name, IReadOnlyList<string> RequiredFor);
