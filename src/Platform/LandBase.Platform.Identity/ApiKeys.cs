using System.Security.Cryptography;
using System.Text;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Identity;

/// <summary>
/// API key format (ADR-069): "lck_&lt;prefix&gt;_&lt;secret&gt;". The prefix (12 lowercase hex characters) is stored in clear and used to find the key;
/// the secret (32 random bytes, base64url) is stored only as SHA-256 and compared in constant time. The full key is shown once, at creation.
/// </summary>
public static class ApiKeyFormat
{
    public const string HeaderName = "X-Api-Key";
    private const string Scheme = "lck_";
    public const int PrefixLength = 12;

    public static (string Key, string Prefix, byte[] Hash) Generate()
    {
        var prefix = Convert.ToHexString(RandomNumberGenerator.GetBytes(PrefixLength / 2)).ToLowerInvariant();
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return ($"{Scheme}{prefix}_{secret}", prefix, Hash(secret));
    }

    /// <summary>Splits a presented key; null when it does not have the expected shape (no database lookup is made then).</summary>
    public static (string Prefix, string Secret)? Parse(string? key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > 200 || !key.StartsWith(Scheme, StringComparison.Ordinal)) return null;
        var rest = key[Scheme.Length..];
        if (rest.Length < PrefixLength + 2 || rest[PrefixLength] != '_') return null;
        var prefix = rest[..PrefixLength];
        if (!prefix.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')) return null;
        return (prefix, rest[(PrefixLength + 1)..]);
    }

    /// <summary>The prefix of a presented key, for rate-limit partitioning (never the secret).</summary>
    public static string? PrefixOf(string? key) => Parse(key)?.Prefix;

    public static byte[] Hash(string secret) => SHA256.HashData(Encoding.UTF8.GetBytes(secret));
}

public sealed record CreateApiClientRequest(string? ClientName, IReadOnlyList<long>? LegalEntityIds, DateTime? ExpiresAt);
/// <summary>Returned once at creation: <see cref="Key"/> is never stored or shown again.</summary>
public sealed record CreatedApiClient(long Id, long ServiceUserId, string ClientName, string KeyPrefix, string Key, DateTime? ExpiresAt);
public sealed record ApiClientDto(long Id, string ClientName, string KeyPrefix, string Status, DateTime? ExpiresAt, DateTime? LastUsedAt, long ServiceUserId,
    string ServiceUserName, DateTime CreatedAt, DateTime? RevokedAt, IReadOnlyList<long> LegalEntityIds);

/// <summary>
/// Partner API clients (ADR-069). Each client gets its own service account (core.AppUser, UserType SYSTEM, no password) that belongs to the chosen
/// legal entities; what it may do comes from ordinary role assignments on that account. core.ApiClient and core.AppUser are outside row-level
/// security, so every statement filters on the caller's tenant explicitly. The secret never reaches the audit trail.
/// </summary>
public sealed class ApiClientAdministration(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit, IClock clock)
    : RepositoryBase(db)
{
    public async Task<IReadOnlyList<ApiClientDto>> ListAsync()
    {
        permissions.Ensure(PlatformPermissions.ApiClientManage);
        var rows = (await QueryAsync<(long Id, string ClientName, string KeyPrefix, string Status, DateTime? ExpiresAt, DateTime? LastUsedAt, long ServiceUserId,
            string ServiceUserName, DateTime CreatedAt, DateTime? RevokedAt)>("""
            SELECT ac.Id, ac.ClientName, ac.KeyPrefix, ac.Status, ac.ExpiresAt, ac.LastUsedAt, ac.ServiceUserId, u.UserName AS ServiceUserName, ac.CreatedAt, ac.RevokedAt
            FROM core.ApiClient ac JOIN core.AppUser u ON u.Id = ac.ServiceUserId
            WHERE ac.TenantId = @TenantId AND ac.IsDeleted = 0 ORDER BY ac.Id DESC;
            """, new { me.TenantId })).ToList();
        var ids = rows.Select(r => r.ServiceUserId).ToArray();
        var les = ids.Length == 0 ? [] : (await QueryAsync<(long UserId, long LegalEntityId)>(
            "SELECT UserId, LegalEntityId FROM core.UserLegalEntity WHERE UserId IN @ids AND TenantId = @TenantId", new { ids, me.TenantId })).ToList();
        return rows.Select(r => new ApiClientDto(r.Id, r.ClientName, r.KeyPrefix, r.Status, r.ExpiresAt, r.LastUsedAt, r.ServiceUserId, r.ServiceUserName,
            r.CreatedAt, r.RevokedAt, les.Where(l => l.UserId == r.ServiceUserId).Select(l => l.LegalEntityId).Order().ToList())).ToList();
    }

    public async Task<CreatedApiClient> CreateAsync(CreateApiClientRequest req, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.ApiClientManage);
        var name = req.ClientName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 150) throw ValidationException.For("clientName", "Tên hệ thống đối tác 1–150 ký tự.");
        var les = (req.LegalEntityIds ?? []).Distinct().ToList();
        if (les.Count == 0) throw ValidationException.For("legalEntityIds", "Chọn ít nhất một pháp nhân.");
        if (req.ExpiresAt is { } exp && exp <= clock.UtcNow) throw ValidationException.For("expiresAt", "Ngày hết hạn phải ở tương lai.");
        var (key, prefix, hash) = ApiKeyFormat.Generate();
        var userName = "api-" + prefix;

        return await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM core.LegalEntity WHERE Id IN @les AND IsDeleted = 0", new { les }) != les.Count)
                throw ValidationException.For("legalEntityIds", "Có pháp nhân không tồn tại.");
            var email = userName + "@api-client.invalid";
            // Service account: no password (sign-in refuses SYSTEM), no password change, never in the users list.
            var serviceUserId = await ScalarAsync<long>("""
                INSERT core.AppUser (TenantId, UserName, Email, NormalizedEmail, PasswordHash, FullName, UserType, MustChangePassword, NotifyByEmail, CreatedBy)
                OUTPUT inserted.Id VALUES (@TenantId, @userName, @email, UPPER(@email), NULL, @name, 'SYSTEM', 0, 0, @UserId);
                """, new { me.TenantId, userName, email, name, me.UserId });
            foreach (var le in les)
                await ExecAsync("""
                    INSERT core.UserLegalEntity (TenantId, UserId, LegalEntityId, IsDefault, CreatedBy) VALUES (@TenantId, @serviceUserId, @le, @IsDefault, @UserId);
                    """, new { me.TenantId, serviceUserId, le, IsDefault = le == les[0], me.UserId });
            var id = await ScalarAsync<long>("""
                INSERT core.ApiClient (TenantId, ServiceUserId, ClientName, KeyPrefix, KeyHash, ExpiresAt, Status, CreatedBy)
                OUTPUT inserted.Id VALUES (@TenantId, @serviceUserId, @name, @prefix, @hash, @ExpiresAt, 'ACTIVE', @UserId);
                """, new { me.TenantId, serviceUserId, name, prefix, hash, req.ExpiresAt, me.UserId });
            await audit.WriteAsync("CREATE", "core.ApiClient", id, null,
                new { ClientName = name, KeyPrefix = prefix, ServiceUserId = serviceUserId, LegalEntityIds = les, req.ExpiresAt }, null, ct);
            return new CreatedApiClient(id, serviceUserId, name, prefix, key, req.ExpiresAt);
        }, ct: ct);
    }

    /// <summary>Revokes the key (effective on the next request) and locks its service account. Rotation = create a new client, then revoke the old one.</summary>
    public async Task RevokeAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.ApiClientManage);
        await Db.InTransactionAsync(async () =>
        {
            var row = await FirstAsync<(long ServiceUserId, string Status, string KeyPrefix)?>("""
                SELECT ServiceUserId, Status, KeyPrefix FROM core.ApiClient WITH (UPDLOCK) WHERE Id = @id AND TenantId = @TenantId AND IsDeleted = 0;
                """, new { id, me.TenantId }) ?? throw new NotFoundException("Khoá API", id);
            if (row.Status == "REVOKED") throw new BusinessRuleException("API_CLIENT_ALREADY_REVOKED", "Khoá API đã bị thu hồi.");
            await ExecAsync("""
                UPDATE core.ApiClient SET Status = 'REVOKED', RevokedAt = SYSUTCDATETIME(), RevokedBy = @UserId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND TenantId = @TenantId;
                UPDATE core.AppUser SET IsLocked = 1, SecurityStamp = NEWID(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @ServiceUserId AND TenantId = @TenantId AND UserType = 'SYSTEM';
                """, new { id, me.TenantId, me.UserId, row.ServiceUserId });
            await audit.WriteAsync("REVOKE", "core.ApiClient", id, new { row.Status }, new { Status = "REVOKED", row.KeyPrefix, row.ServiceUserId }, null, ct);
        }, ct: ct);
    }
}
