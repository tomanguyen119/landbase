using System.Security.Cryptography;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Documents;

public sealed record ShareLinkRequest(int? VersionNo, int? ExpiresInHours, int? MaxDownloads, string? Note);
/// <summary>Returned once, at creation: <see cref="Token"/> and <see cref="Url"/> are never stored or shown again.</summary>
public sealed record CreatedShareLink(long Id, long DocumentId, int VersionNo, string Token, string Url, DateTime ExpiresAt, int? MaxDownloads, string? Note);
public sealed record ShareLinkDto(long Id, long DocumentId, int VersionNo, DateTime ExpiresAt, int? MaxDownloads, int DownloadCount, string? Note,
    string Status, string State, DateTime CreatedAt, long? CreatedBy, DateTime? RevokedAt, long? RevokedBy, DateTime? LastAccessAt);
public sealed record ShareLinkList(IReadOnlyList<ShareLinkDto> Items, int MaxDays);

/// <summary>
/// External share links (ADR-070). A holder of doc.document.share (sensitive, step-up) creates a time-limited link to ONE version:
///  • never for LEGAL_CONFIDENTIAL (DOC_SHARE_CONFIDENTIAL) nor, with a scanner configured, for a version not scanned CLEAN (DOC_SHARE_NOT_SCANNED);
///  • expiry 1 hour … Documents:ShareMaxDays (default 7 days); optional download limit (1–1000) and note;
///  • token = 32 random bytes, base64url, returned once; only its SHA-256 is stored (doc.ShareLink, no RLS – looked up by hash before the
///    tenant is known, so every other query here filters TenantId explicitly and then loads the document through RLS);
///  • creation and revocation are audited on the document.
/// </summary>
public sealed partial class DocumentService
{
    public const string PublicSharePath = "/api/v1/public/doc-share/";

    public async Task<CreatedShareLink> CreateShareLinkAsync(long documentId, ShareLinkRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.DocumentView);
        permissions.Ensure(PlatformPermissions.DocumentShare);
        var doc = await LoadReadableAsync(documentId);
        if (doc.Confidentiality == "LEGAL_CONFIDENTIAL")
            throw new BusinessRuleException("DOC_SHARE_CONFIDENTIAL", "Tài liệu mật (LEGAL_CONFIDENTIAL) không được chia sẻ ra ngoài.");
        if (doc.Status != "ACTIVE") throw new BusinessRuleException("DOC_ARCHIVED", "Tài liệu đã lưu trữ, không chia sẻ được.");
        var maxHours = options.ShareMaxDays * 24;
        var hours = r.ExpiresInHours ?? maxHours;
        if (hours < 1 || hours > maxHours) throw ValidationException.For("expiresInHours", $"Thời hạn từ 1 giờ đến {options.ShareMaxDays} ngày.");
        if (r.MaxDownloads is < 1 or > 1000) throw ValidationException.For("maxDownloads", "Số lượt tải tối đa từ 1 đến 1000.");
        var note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
        if (note is { Length: > 500 }) throw ValidationException.For("note", "Ghi chú tối đa 500 ký tự.");

        var versionNo = r.VersionNo ?? doc.CurrentVersionNo;
        var scan = await FirstAsync<string>("SELECT ScanStatus FROM doc.DocumentVersion WHERE DocumentId = @documentId AND VersionNo = @versionNo",
            new { documentId, versionNo }) ?? throw new NotFoundException("Phiên bản tài liệu", $"{documentId}/{versionNo}");
        if (scanner is not null && scan != "CLEAN")
            throw new BusinessRuleException("DOC_SHARE_NOT_SCANNED", "Phiên bản này chưa được quét virus sạch nên không chia sẻ ra ngoài được.");

        var token = ShareTokens.NewToken();
        var expiresAt = clock.UtcNow.AddHours(hours);
        return await Db.InTransactionAsync(async () =>
        {
            var id = await ScalarAsync<long>("""
                INSERT doc.ShareLink (TenantId, LegalEntityId, DocumentId, VersionNo, TokenHash, ExpiresAt, MaxDownloads, Note, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @LegalEntityId, @documentId, @versionNo, @hash, @expiresAt, @MaxDownloads, @note, @UserId);
                """, new { me.TenantId, doc.LegalEntityId, documentId, versionNo, hash = ShareTokens.Hash(token), expiresAt, r.MaxDownloads, note, me.UserId });
            await audit.WriteAsync("SHARE_LINK_CREATED", EntityName, documentId, after: new { shareLinkId = id, versionNo, expiresAt, r.MaxDownloads, note },
                legalEntityId: doc.LegalEntityId, ct: ct);
            return new CreatedShareLink(id, documentId, versionNo, token, PublicSharePath + token, expiresAt, r.MaxDownloads, note);
        }, ct: ct);
    }

    public async Task<ShareLinkList> ListShareLinksAsync(long documentId)
    {
        permissions.Ensure(PlatformPermissions.DocumentView);
        permissions.Ensure(PlatformPermissions.DocumentShare);
        var doc = await LoadReadableAsync(documentId);
        var rows = await QueryAsync<ShareRow>($"""
            SELECT {ShareColumns} FROM doc.ShareLink
            WHERE TenantId = @TenantId AND LegalEntityId = @LegalEntityId AND DocumentId = @documentId AND IsDeleted = 0
            ORDER BY Id DESC;
            """, new { me.TenantId, doc.LegalEntityId, documentId });
        var now = clock.UtcNow;
        return new ShareLinkList(rows.Select(x => x.ToDto(now)).ToList(), options.ShareMaxDays);
    }

    public async Task<ShareLinkDto> RevokeShareLinkAsync(long shareLinkId, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.DocumentView);
        permissions.Ensure(PlatformPermissions.DocumentShare);
        var link = await FirstAsync<ShareRow>($"SELECT {ShareColumns} FROM doc.ShareLink WHERE Id = @shareLinkId AND TenantId = @TenantId AND IsDeleted = 0",
            new { shareLinkId, me.TenantId }) ?? throw new NotFoundException("Link chia sẻ", shareLinkId);
        var doc = await LoadReadableAsync(link.DocumentId); // RLS + class: someone who cannot see the document cannot touch its links
        if (doc.LegalEntityId != link.LegalEntityId) throw new NotFoundException("Link chia sẻ", shareLinkId);
        return await Db.InTransactionAsync(async () =>
        {
            var changed = await ExecAsync("""
                UPDATE doc.ShareLink SET Status = 'REVOKED', RevokedAt = SYSUTCDATETIME(), RevokedBy = @UserId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @shareLinkId AND TenantId = @TenantId AND Status = 'ACTIVE';
                """, new { shareLinkId, me.TenantId, me.UserId });
            if (changed == 0) throw new BusinessRuleException("DOC_SHARE_ALREADY_REVOKED", "Link đã bị thu hồi trước đó.");
            await audit.WriteAsync("SHARE_LINK_REVOKED", EntityName, link.DocumentId, after: new { shareLinkId, link.VersionNo },
                legalEntityId: link.LegalEntityId, ct: ct);
            var after = await FirstAsync<ShareRow>($"SELECT {ShareColumns} FROM doc.ShareLink WHERE Id = @shareLinkId AND TenantId = @TenantId",
                new { shareLinkId, me.TenantId });
            return after!.ToDto(clock.UtcNow);
        }, ct: ct);
    }

    private const string ShareColumns = """
        Id, LegalEntityId, DocumentId, VersionNo, ExpiresAt, MaxDownloads, DownloadCount, Note, Status, CreatedAt, CreatedBy, RevokedAt, RevokedBy, LastAccessAt
        """;

    private sealed record ShareRow(long Id, long LegalEntityId, long DocumentId, int VersionNo, DateTime ExpiresAt, int? MaxDownloads, int DownloadCount,
        string? Note, string Status, DateTime CreatedAt, long? CreatedBy, DateTime? RevokedAt, long? RevokedBy, DateTime? LastAccessAt)
    {
        public ShareLinkDto ToDto(DateTime now) => new(Id, DocumentId, VersionNo, ExpiresAt, MaxDownloads, DownloadCount, Note, Status,
            ShareTokens.State(Status, ExpiresAt, MaxDownloads, DownloadCount, now), CreatedAt, CreatedBy, RevokedAt, RevokedBy, LastAccessAt);
    }
}

/// <summary>Token format and state rules shared by the internal service and the public endpoint.</summary>
public static class ShareTokens
{
    /// <summary>32 random bytes, base64url without padding (43 characters).</summary>
    public static string NewToken() => Base64Url(RandomNumberGenerator.GetBytes(32));

    public static byte[] Hash(string token) => SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(token));

    /// <summary>Only the exact shape of an issued token is looked up (anything else is "not found" without touching the database).</summary>
    public static bool IsWellFormed(string? token) =>
        token is { Length: 43 } && token.All(c => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_');

    /// <summary>ACTIVE / EXPIRED / REVOKED / LIMIT_REACHED as seen at <paramref name="now"/>; revocation wins, then expiry, then the limit.</summary>
    public static string State(string status, DateTime expiresAt, int? maxDownloads, int downloadCount, DateTime now) =>
        status == "REVOKED" ? "REVOKED"
        : expiresAt <= now ? "EXPIRED"
        : maxDownloads is { } m && downloadCount >= m ? "LIMIT_REACHED"
        : "ACTIVE";

    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>404 for every refused public share request – it never says whether the link expired, was revoked or never existed.</summary>
public sealed class ShareLinkUnavailableException() : AppException("NOT_FOUND", "Liên kết không tồn tại hoặc đã hết hiệu lực.", 404);

/// <summary>
/// Anonymous side of share links: GET /api/v1/public/doc-share/{token}. The link row is found by the token's SHA-256 (doc.ShareLink has no RLS);
/// everything after that runs in the data context of the link's creator, tenant and legal entity, so RLS limits the document read. Every
/// request that matches a link is written to doc.ShareLinkAccess (IP, time, result); a download counts only when it is served, and the
/// count is taken with one conditional UPDATE so concurrent requests cannot exceed the limit.
/// </summary>
public sealed class PublicDocumentShares(DbSessionFactory sessions, IFileStorage storage, IClock clock, IMalwareScanner? scanner = null)
{
    private sealed record Link(long Id, long TenantId, long LegalEntityId, long DocumentId, int VersionNo, long? CreatedBy, DateTime ExpiresAt,
        int? MaxDownloads, int DownloadCount, string Status);
    private sealed record Version(string StorageKey, string FileName, string ContentType, long FileSize, string ScanStatus, string Confidentiality);

    public async Task<DownloadFile> OpenAsync(string token, string? ipAddress, string? userAgent, string? correlationId, CancellationToken ct = default)
    {
        if (!ShareTokens.IsWellFormed(token)) throw new ShareLinkUnavailableException();
        Link? link;
        await using (var lookup = sessions.Open(new DataContext { CorrelationId = correlationId }))
        {
            link = await lookup.Connection.QueryFirstOrDefaultAsync<Link>("""
                SELECT s.Id, s.TenantId, s.LegalEntityId, s.DocumentId, s.VersionNo, s.CreatedBy, s.ExpiresAt, s.MaxDownloads, s.DownloadCount, s.Status
                FROM doc.ShareLink s JOIN core.Tenant t ON t.Id = s.TenantId
                WHERE s.TokenHash = @hash AND s.IsDeleted = 0 AND t.Status = 'ACTIVE';
                """, new { hash = ShareTokens.Hash(token) });
        }
        if (link?.CreatedBy is null) throw new ShareLinkUnavailableException();

        var context = DataContext.ForUser(link.TenantId, link.CreatedBy.Value, [link.LegalEntityId], correlationId);
        await using var db = sessions.Open(context);
        var ip = Trim(ipAddress, 64);
        var ua = Trim(userAgent, 300);
        Stream? content = null;
        var (result, file) = await db.InTransactionAsync(async () =>
        {
            var v = await db.Connection.QueryFirstOrDefaultAsync<Version>("""
                SELECT v.StorageKey, v.FileName, v.ContentType, v.FileSize, v.ScanStatus, d.Confidentiality
                FROM doc.DocumentVersion v JOIN doc.Document d ON d.Id = v.DocumentId
                WHERE d.Id = @DocumentId AND d.IsDeleted = 0 AND d.Status = 'ACTIVE' AND v.VersionNo = @VersionNo;
                """, new { link.DocumentId, link.VersionNo }, db.Transaction);
            var now = clock.UtcNow;
            var state = ShareTokens.State(link.Status, link.ExpiresAt, link.MaxDownloads, link.DownloadCount, now);
            if (state == "ACTIVE" && (v is null || v.Confidentiality == "LEGAL_CONFIDENTIAL" || (scanner is not null && v.ScanStatus != "CLEAN")))
                state = "UNAVAILABLE";
            if (state == "ACTIVE")
            {
                var counted = await db.Connection.ExecuteAsync("""
                    UPDATE doc.ShareLink SET DownloadCount = DownloadCount + 1, LastAccessAt = @now
                    WHERE Id = @Id AND TenantId = @TenantId AND Status = 'ACTIVE' AND ExpiresAt > @now
                      AND (MaxDownloads IS NULL OR DownloadCount < MaxDownloads);
                    """, new { link.Id, link.TenantId, now }, db.Transaction);
                if (counted == 0) state = "LIMIT_REACHED"; // lost a race with another download, or revoked / expired meanwhile
            }
            await db.Connection.ExecuteAsync("""
                INSERT doc.ShareLinkAccess (TenantId, ShareLinkId, Result, IpAddress, UserAgent) VALUES (@TenantId, @Id, @result, @ip, @ua);
                """, new { link.TenantId, link.Id, result = state == "ACTIVE" ? "SERVED" : state, ip, ua }, db.Transaction);
            if (state != "ACTIVE") return (state, (Version?)null);
            // Open the content before committing: a missing object rolls the count back.
            try { content = await storage.OpenReadAsync(v!.StorageKey, ct); }
            catch (FileNotFoundException) { throw new UpstreamException("DOC_CONTENT_MISSING", "Không đọc được nội dung tệp."); }
            return (state, v);
        }, ct: ct);
        if (result != "ACTIVE" || file is null || content is null) throw new ShareLinkUnavailableException();
        return new DownloadFile(content, file.FileName, file.ContentType, file.FileSize);
    }

    private static string? Trim(string? s, int max) => string.IsNullOrEmpty(s) ? null : s.Length > max ? s[..max] : s;
}
