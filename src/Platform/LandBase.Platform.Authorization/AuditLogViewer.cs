using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Authorization;

/// <summary>Filters of the activity log (ADR-103). Dates are Vietnam calendar days (UTC+7); <see cref="EntityName"/> matches a prefix
/// ("crm." = every CRM table); <see cref="Action"/> matches exactly.</summary>
public sealed record AuditLogQuery(DateOnly? From, DateOnly? To, long? UserId, string? EntityName, long? EntityId, string? Action, int Page = 1,
    int PageSize = 50);

public sealed record AuditLogItem(long Id, DateTime CreatedAt, long? UserId, string? UserName, string? UserFullName, string Action, string EntityName,
    long? EntityId, long? LegalEntityId, bool HasBefore, bool HasAfter, string? CorrelationId);

/// <summary>One changed top-level field: values are already masked.</summary>
public sealed record AuditChange(string Field, JsonNode? Before, JsonNode? After);

public sealed record AuditLogDetail(AuditLogItem Entry, JsonNode? Before, JsonNode? After, IReadOnlyList<AuditChange> Changes);

/// <summary>
/// ADR-103: read-only viewer of core.AuditLog (append-only; the runtime login cannot UPDATE/DELETE it, V100). Permission core.audit.view
/// (sensitive; implicit for tenant administrators). The tenant comes from RLS; rows of a legal entity outside the caller's working context
/// (X-Legal-Entity-Id) are hidden, tenant-level rows (no legal entity) are shown. Personal data is masked before it leaves the server: values
/// under personal-data keys (phone, e-mail, identity number, date of birth, bank account), secrets (password, token, hash, key) and anything
/// that looks like a ciphertext / hash (long base64) – the log is never a way around field-level encryption.
/// </summary>
public sealed partial class AuditLogViewer(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IUserDirectory users) : RepositoryBase(db)
{
    public const int MaxRangeDays = 366;
    public const int DefaultRangeDays = 30;
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    private sealed record Row(long Id, DateTime CreatedAt, long? UserId, string Action, string EntityName, long? EntityId, long? LegalEntityId,
        string? BeforeJson, string? AfterJson, string? CorrelationId);

    public async Task<PagedResult<AuditLogItem>> ListAsync(AuditLogQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AuditView);
        var to = q.To ?? DateOnly.FromDateTime(DateTime.UtcNow + VietnamOffset);
        var from = q.From ?? to.AddDays(-DefaultRangeDays);
        if (from > to) throw ValidationException.For("from", "Ngày bắt đầu sau ngày kết thúc.");
        if (to.DayNumber - from.DayNumber > MaxRangeDays) throw ValidationException.For("from", $"Khoảng thời gian tối đa {MaxRangeDays} ngày.");
        var page = Math.Clamp(q.Page, 1, 100_000);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var entity = string.IsNullOrWhiteSpace(q.EntityName) ? null : q.EntityName.Trim();
        if (entity is { Length: > 100 }) throw ValidationException.For("entityName", "Tối đa 100 ký tự.");
        var action = string.IsNullOrWhiteSpace(q.Action) ? null : q.Action.Trim().ToUpperInvariant();
        if (action is { Length: > 50 }) throw ValidationException.For("action", "Tối đa 50 ký tự.");
        var p = new
        {
            FromUtc = from.ToDateTime(TimeOnly.MinValue) - VietnamOffset,
            ToUtc = to.AddDays(1).ToDateTime(TimeOnly.MinValue) - VietnamOffset,
            q.UserId,
            EntityPrefix = entity is null ? null : EscapeLike(entity) + "%",
            q.EntityId,
            Action = action,
            Les = me.LegalEntityIds.ToArray(),
            Offset = (page - 1) * size,
            Size = size,
        };
        const string where = """
            WHERE CreatedAt >= @FromUtc AND CreatedAt < @ToUtc
              AND (LegalEntityId IS NULL OR LegalEntityId IN @Les)
              AND (@UserId IS NULL OR UserId = @UserId)
              AND (@EntityPrefix IS NULL OR EntityName LIKE @EntityPrefix ESCAPE '\')
              AND (@EntityId IS NULL OR EntityId = @EntityId)
              AND (@Action IS NULL OR Action = @Action)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM core.AuditLog {where};", p);
        var rows = (await QueryAsync<Row>($"""
            SELECT Id, CreatedAt, UserId, Action, EntityName, EntityId, LegalEntityId,
                   CASE WHEN BeforeJson IS NULL THEN NULL ELSE N'1' END AS BeforeJson, CASE WHEN AfterJson IS NULL THEN NULL ELSE N'1' END AS AfterJson,
                   CorrelationId
            FROM core.AuditLog {where}
            ORDER BY CreatedAt DESC, Id DESC OFFSET @Offset ROWS FETCH NEXT @Size ROWS ONLY;
            """, p)).ToList();
        var names = await NamesAsync(rows, ct);
        return new PagedResult<AuditLogItem>(rows.Select(r => Item(r, names)).ToList(), page, size, total);
    }

    public async Task<AuditLogDetail> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AuditView);
        var row = await FirstAsync<Row>("""
            SELECT Id, CreatedAt, UserId, Action, EntityName, EntityId, LegalEntityId, BeforeJson, AfterJson, CorrelationId
            FROM core.AuditLog WHERE Id = @id AND (LegalEntityId IS NULL OR LegalEntityId IN @Les);
            """, new { id, Les = me.LegalEntityIds.ToArray() }) ?? throw new NotFoundException("Nhật ký", id);
        var names = await NamesAsync([row], ct);
        var before = Mask(Parse(row.BeforeJson));
        var after = Mask(Parse(row.AfterJson));
        return new AuditLogDetail(Item(row, names), before, after, Changes(before, after));
    }

    private async Task<IReadOnlyDictionary<long, DirectoryUser>> NamesAsync(IReadOnlyCollection<Row> rows, CancellationToken ct)
    {
        var ids = rows.Where(r => r.UserId is not null).Select(r => r.UserId!.Value).Distinct().ToList();
        return ids.Count == 0 ? new Dictionary<long, DirectoryUser>() : (await users.GetUsersAsync(ids, ct)).ToDictionary(u => u.Id);
    }

    private static AuditLogItem Item(Row r, IReadOnlyDictionary<long, DirectoryUser> names)
    {
        var u = r.UserId is { } uid && names.TryGetValue(uid, out var x) ? x : null;
        return new AuditLogItem(r.Id, DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc), r.UserId, u?.UserName, u?.FullName, r.Action, r.EntityName,
            r.EntityId, r.LegalEntityId, r.BeforeJson is not null, r.AfterJson is not null, r.CorrelationId);
    }

    private static string EscapeLike(string s) => s.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_").Replace("[", @"\[");

    private static JsonNode? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonNode.Parse(json); }
        catch (JsonException) { return JsonValue.Create("[không đọc được]"); }
    }

    /// <summary>Top-level fields whose value differs (an object on both sides); otherwise one pseudo-field "(giá trị)".</summary>
    public static IReadOnlyList<AuditChange> Changes(JsonNode? before, JsonNode? after)
    {
        if (before is null && after is null) return [];
        if (before is JsonObject b || after is JsonObject)
        {
            var bo = before as JsonObject;
            var ao = after as JsonObject;
            if ((before is not null && bo is null) || (after is not null && ao is null))
                return [new AuditChange("(giá trị)", before?.DeepClone(), after?.DeepClone())];
            var keys = (bo?.Select(k => k.Key) ?? []).Concat(ao?.Select(k => k.Key) ?? []).Distinct(StringComparer.Ordinal);
            var list = new List<AuditChange>();
            foreach (var k in keys)
            {
                var x = bo is not null && bo.TryGetPropertyValue(k, out var bx) ? bx : null;
                var y = ao is not null && ao.TryGetPropertyValue(k, out var ay) ? ay : null;
                if (!JsonNode.DeepEquals(x, y)) list.Add(new AuditChange(k, x?.DeepClone(), y?.DeepClone()));
            }
            return list;
        }
        return JsonNode.DeepEquals(before, after) ? [] : [new AuditChange("(giá trị)", before?.DeepClone(), after?.DeepClone())];
    }

    /// <summary>Masks personal data and secrets in place (see the class summary). Public for unit tests.</summary>
    public static JsonNode? Mask(JsonNode? node, string? key = null)
    {
        switch (node)
        {
            case null: return null;
            case JsonObject o:
                foreach (var name in o.Select(p => p.Key).ToList())
                {
                    var child = o[name];
                    var masked = Mask(child, name);
                    if (!ReferenceEquals(child, masked)) o[name] = masked;
                }
                return o;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++)
                {
                    var child = a[i];
                    var masked = Mask(child, key);
                    if (!ReferenceEquals(child, masked)) a[i] = masked;
                }
                return a;
            case JsonValue v:
                var kind = KindOf(key);
                if (kind == Kind.Secret) return JsonValue.Create("***");
                if (v.GetValueKind() != JsonValueKind.String) return kind == Kind.None ? v : JsonValue.Create("***");
                var s = v.GetValue<string>();
                if (kind == Kind.None) return LooksEncrypted(s) ? JsonValue.Create("[đã mã hoá]") : v;
                if (kind == Kind.Masked || s.Contains('*')) return v;   // already masked by the writer
                return JsonValue.Create(kind switch
                {
                    Kind.Phone => Pii.NormalizePhone(s) is { } ph ? Pii.MaskPhone(ph) : "***",
                    Kind.Email => Pii.NormalizeEmail(s) is { } em ? Pii.MaskEmail(em) : "***",
                    Kind.IdNumber => Pii.NormalizeIdNumber(s) is { } idn ? Pii.MaskIdNumber(idn) : "***",
                    _ => "***",
                });
            default: return node;
        }
    }

    private enum Kind { None, Masked, Secret, Phone, Email, IdNumber, Other }

    private static Kind KindOf(string? key)
    {
        if (string.IsNullOrEmpty(key)) return Kind.None;
        var k = key.ToLowerInvariant().Replace("_", "");
        if (k.Contains("masked")) return Kind.Masked;
        if (k.Contains("password") || k.Contains("secret") || k.Contains("token") || k.EndsWith("hash") || k.EndsWith("enc") || k == "apikey"
            || k.Contains("privatekey")) return Kind.Secret;
        if (k.Contains("phone") || k.Contains("mobile") || k.Contains("zalo")) return Kind.Phone;
        if (k.Contains("email")) return Kind.Email;
        if (k.Contains("idnumber") || k.Contains("identitynumber") || k.Contains("passport") || k.Contains("citizenid")) return Kind.IdNumber;
        if (k.Contains("dateofbirth") || k == "dob" || k.Contains("birthdate") || k.Contains("bankaccountno") || k.Contains("accountnumber"))
            return Kind.Other;
        return Kind.None;
    }

    private static bool LooksEncrypted(string s) =>
        s.Length >= 40 && Base64Rx().IsMatch(s) && s.Any(char.IsAsciiDigit) && s.Any(char.IsAsciiLetterLower) && s.Any(char.IsAsciiLetterUpper);

    [GeneratedRegex("^[A-Za-z0-9+/]+={0,2}$")] private static partial Regex Base64Rx();
}
