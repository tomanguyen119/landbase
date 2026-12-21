using System.Text.Json;
using LandBase.Modules.Crm.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Crm;

/// <summary>The approved CRM_PROTECTION_POLICY value (LD-006). Scope NONE – or no approved row – means no protection is written.</summary>
internal sealed record ProtectionPolicy(string Scope, int ProtectionDays, bool ExtendOnActivity, ResolvedRule Rule)
{
    public static readonly string[] Scopes = ["NONE", "SALE", "AGENCY"];

    public const string ValueSchema =
        """{"type":"object","required":["scope","protectionDays","extendOnActivity"],"properties":{"scope":{"enum":["NONE","SALE","AGENCY"]},"protectionDays":{"type":"integer","minimum":1,"maximum":365},"extendOnActivity":{"type":"boolean"}}}""";

    /// <summary>The policy in force for the scope, or null when none is approved or its scope is NONE.</summary>
    public static async Task<ProtectionPolicy?> ResolveAsync(IBusinessRules rules, long legalEntityId, long? projectId, DateOnly date, CancellationToken ct)
    {
        var rule = await rules.ResolveAsync(CrmRules.ProtectionPolicy, new RuleScope(legalEntityId, projectId), date, ct);
        if (rule is null) return null;
        using var doc = JsonDocument.Parse(rule.ValueJson);
        var root = doc.RootElement;
        var scope = root.TryGetProperty("scope", out var s) ? s.GetString() ?? "NONE" : "NONE";
        if (scope == "NONE" || !Scopes.Contains(scope)) return null;
        var days = root.TryGetProperty("protectionDays", out var d) && d.TryGetInt32(out var n) ? n : 0;
        if (days is < 1 or > 365) return null;   // the schema refuses it on approval; never invent a period
        var extend = root.TryGetProperty("extendOnActivity", out var e) && e.ValueKind == JsonValueKind.True;
        return new ProtectionPolicy(scope, days, extend, rule);
    }
}

/// <summary>
/// LD-006 – customer protection (crm.CustomerProtection). Rows are written when a customer is registered (created, or created by lead conversion) or
/// assigned (crm.customer.reassign) under an active CRM_PROTECTION_POLICY; a transfer ends the active row and opens a new one. Expiry is by time
/// (ToAt); an expired ACTIVE row is closed lazily when a new one is opened. Every write runs in the caller's database transaction and is audited.
/// The legacy manual <c>crm.Customer.ProtectedUntil</c> (ADR-116) is unchanged and still checked by its own callers.
/// </summary>
public sealed class CustomerProtectionService(IDbSession db, ICurrentUser me, IBusinessRules rules, IAuditLog audit, IClock clock)
    : RepositoryBase(db), ICustomerProtection
{
    public const string Entity = "crm.CustomerProtection";

    public async Task<bool> CanTransactAsync(long customerId, long sellerUserId, long? agencyPartnerId, CancellationToken ct = default)
    {
        var p = await FirstAsync<(string ProtectionScope, long? OwnerUserId, long? AgencyPartnerId)>("""
            SELECT TOP (1) ProtectionScope, OwnerUserId, AgencyPartnerId FROM crm.CustomerProtection
            WHERE CustomerId = @customerId AND Status = 'ACTIVE' AND IsDeleted = 0 AND ToAt > @now;
            """, new { customerId, now = clock.UtcNow });
        if (p == default) return true;
        return p.ProtectionScope == "AGENCY" ? agencyPartnerId is { } a && a == p.AgencyPartnerId : p.OwnerUserId == sellerUserId;
    }

    /// <summary>
    /// Opens a protection for <paramref name="ownerUserId"/> (and the agency, for scope AGENCY) when the policy of the legal entity / project is active.
    /// A registration never takes over a protection still running for someone else (first registration wins); a REASSIGN is preceded by
    /// <see cref="EndAsync"/>. <paramref name="until"/> overrides the policy's end (a date the reassigning manager set). Returns the new row id or null.
    /// </summary>
    public async Task<long?> OpenAsync(long customerId, long ownerUserId, long? agencyPartnerId, long legalEntityId, long? projectId, string source,
        DateTime? until, CancellationToken ct)
    {
        var policy = await ProtectionPolicy.ResolveAsync(rules, legalEntityId, projectId, clock.BusinessToday, ct);
        if (policy is null) return null;
        if (policy.Scope == "AGENCY" && agencyPartnerId is null) return null;   // AGENCY protects what an agency brought – nothing to protect
        var now = clock.UtcNow;
        var to = until is { } u && u > now ? u : now.AddDays(policy.ProtectionDays);
        await ExecAsync("""
            UPDATE crm.CustomerProtection SET Status = 'ENDED', EndedAt = @now, EndReason = N'EXPIRED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE CustomerId = @customerId AND Status = 'ACTIVE' AND IsDeleted = 0 AND ToAt <= @now;
            """, new { customerId, now, me.UserId });
        var id = await ScalarAsync<long?>("""
            INSERT INTO crm.CustomerProtection (TenantId, CustomerId, LegalEntityId, ProtectionScope, OwnerUserId, AgencyPartnerId, FromAt, ToAt, Source,
                ProtectionDays, ExtendOnActivity, RuleVersionId, CreatedBy)
            OUTPUT inserted.Id
            SELECT @TenantId, @customerId, @legalEntityId, @Scope, @ownerUserId, @agency, @now, @to, @source, @ProtectionDays, @ExtendOnActivity, @VersionId, @UserId
            WHERE NOT EXISTS (SELECT 1 FROM crm.CustomerProtection WITH (UPDLOCK, HOLDLOCK)
                              WHERE CustomerId = @customerId AND Status = 'ACTIVE' AND IsDeleted = 0);
            """, new { me.TenantId, customerId, legalEntityId, policy.Scope, ownerUserId, agency = agencyPartnerId,
                now, to, source, policy.ProtectionDays, policy.ExtendOnActivity, policy.Rule.VersionId, me.UserId });
        if (id is not { } newId) return null;
        await rules.RecordEvaluationAsync(policy.Rule, Entity, newId, JsonSerializer.Serialize(new { customerId, source }),
            JsonSerializer.Serialize(new { scope = policy.Scope, policy.ProtectionDays, policy.ExtendOnActivity, toAt = to }), ct);
        await audit.WriteAsync("PROTECT", CustomerService.Entity, customerId,
            after: new { protectionId = newId, scope = policy.Scope, ownerUserId, agencyPartnerId, fromAt = now, toAt = to, source }, legalEntityId: legalEntityId, ct: ct);
        return newId;
    }

    /// <summary>Ends the customer's active protection (transfer); returns how many rows were ended (0 or 1).</summary>
    public async Task<int> EndAsync(long customerId, string reason, CancellationToken ct)
    {
        var ended = (await QueryAsync<(long Id, string ProtectionScope, long? OwnerUserId, long? AgencyPartnerId, DateTime ToAt)>("""
            UPDATE crm.CustomerProtection SET Status = 'ENDED', EndedAt = @now, EndReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            OUTPUT inserted.Id, inserted.ProtectionScope, inserted.OwnerUserId, inserted.AgencyPartnerId, deleted.ToAt
            WHERE CustomerId = @customerId AND Status = 'ACTIVE' AND IsDeleted = 0;
            """, new { customerId, now = clock.UtcNow, reason, me.UserId })).ToList();
        foreach (var x in ended)
            await audit.WriteAsync("PROTECTION_END", CustomerService.Entity, customerId,
                before: new { protectionId = x.Id, scope = x.ProtectionScope, x.OwnerUserId, x.AgencyPartnerId, toAt = x.ToAt }, after: new { status = "ENDED", reason }, ct: ct);
        return ended.Count;
    }

    /// <summary>extendOnActivity: a completed activity of the protected sales person moves the end to now + protectionDays (never shortens it).</summary>
    public async Task ExtendOnActivityAsync(long customerId, long userId, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var x = await FirstAsync<(long Id, DateTime ToAt, DateTime NewTo)>("""
            UPDATE crm.CustomerProtection SET ToAt = DATEADD(day, ProtectionDays, @now), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            OUTPUT inserted.Id, deleted.ToAt, inserted.ToAt
            WHERE CustomerId = @customerId AND Status = 'ACTIVE' AND IsDeleted = 0 AND ExtendOnActivity = 1 AND OwnerUserId = @userId
              AND ToAt > @now AND ToAt < DATEADD(day, ProtectionDays, @now);
            """, new { customerId, userId, now });
        if (x != default)
            await audit.WriteAsync("PROTECTION_EXTEND", CustomerService.Entity, customerId, before: new { protectionId = x.Id, toAt = x.ToAt },
                after: new { toAt = x.NewTo }, ct: ct);
    }
}
