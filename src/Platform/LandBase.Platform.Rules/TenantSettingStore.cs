using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Platform.Rules;

/// <summary>core.TenantSetting (ADR-096): the JSON of one key per tenant; RLS keeps it in the tenant. Audited on every change.</summary>
public sealed class TenantSettingStore(IDbSession db, ICurrentUser me, IAuditLog audit) : RepositoryBase(db), ITenantSettings
{
    public const string Entity = "core.TenantSetting";

    public Task<string?> GetAsync(string key, CancellationToken ct = default) =>
        ScalarAsync<string?>("SELECT ValueJson FROM core.TenantSetting WHERE SettingKey = @key AND IsDeleted = 0;", new { key });

    public async Task SetAsync(string key, string valueJson, CancellationToken ct = default) =>
        await Db.InTransactionAsync(async () =>
        {
            var before = await FirstAsync<(long Id, string ValueJson)?>(
                "SELECT Id, ValueJson FROM core.TenantSetting WITH (UPDLOCK, HOLDLOCK) WHERE SettingKey = @key AND IsDeleted = 0;", new { key });
            long id;
            if (before is { } b)
            {
                if (b.ValueJson == valueJson) return;
                await ExecAsync("UPDATE core.TenantSetting SET ValueJson = @valueJson, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @Id;",
                    new { valueJson, me.UserId, b.Id });
                id = b.Id;
            }
            else
                id = await ScalarAsync<long>("""
                    INSERT INTO core.TenantSetting (TenantId, SettingKey, ValueJson, CreatedBy) OUTPUT INSERTED.Id VALUES (@TenantId, @key, @valueJson, @UserId);
                    """, new { me.TenantId, key, valueJson, me.UserId });
            await audit.WriteAsync("UPDATE", Entity, id, before: before is { } x ? new { key, value = x.ValueJson } : null,
                after: new { key, value = valueJson }, ct: ct);
        }, ct: ct);
}
