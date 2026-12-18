namespace LandBase.Platform.Abstractions;

/// <summary>
/// Per-tenant settings of a feature (ADR-096, core.TenantSetting): one JSON value per key. The service that owns a key validates its JSON and checks
/// its own permission before calling <see cref="SetAsync"/>; the store only keeps the value and audits every change. A missing key means "use the
/// feature's recommended default" (the owner applies it; the store never invents values).
/// </summary>
public interface ITenantSettings
{
    /// <summary>The stored JSON of the current tenant, or null when the tenant never set it.</summary>
    Task<string?> GetAsync(string key, CancellationToken ct = default);

    /// <summary>Stores the (already validated) JSON for the current tenant, audited as UPDATE on core.TenantSetting with before / after.</summary>
    Task SetAsync(string key, string valueJson, CancellationToken ct = default);
}

/// <summary>Keys of <see cref="ITenantSettings"/> (upper-case codes).</summary>
public static class TenantSettingKeys
{
    /// <summary>Receivable aging bucket thresholds in days (Report Studio RECEIVABLE_AGING).</summary>
    public const string AgingBuckets = "RPT_AGING_BUCKETS";
    /// <summary>Quiet hours, hourly send limit and service messages in quiet hours of automation rules (ADR-081).</summary>
    public const string AutomationSending = "AUTOMATION_SENDING";
    /// <summary>How amounts are read in words on generated documents (ADR-085).</summary>
    public const string NumberWords = "DOCGEN_NUMBER_WORDS";
}
