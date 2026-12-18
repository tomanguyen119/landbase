using System.Security.Cryptography;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Platform.Documents;

public static class DocumentCategories
{
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
        { "LEGAL", "CONTRACT", "IDENTITY", "PROPERTY", "HANDOVER", "TEMPLATE", "FINANCE", "EVIDENCE", "OTHER" };
    public static readonly IReadOnlySet<string> Confidentiality = new HashSet<string>(StringComparer.Ordinal) { "INTERNAL", "PII", "LEGAL_CONFIDENTIAL" };
}

public sealed record UploadRequest(string Title, string Category, string Confidentiality, string? Description, string? ChangeNote);
public sealed record FileUpload(string FileName, long Length, Stream Content);
public sealed record DocumentVersionDto(int VersionNo, string FileName, string ContentType, long FileSize, string Sha256, string ScanStatus,
    string? ChangeNote, long UploadedBy, DateTime CreatedAt);
public sealed record DocumentDto(long Id, long LegalEntityId, string Title, string Category, string Confidentiality, string? Description,
    int CurrentVersionNo, string Status, DateTime CreatedAt, long? CreatedBy, IReadOnlyList<DocumentVersionDto>? Versions = null);
internal sealed record DocRow(long Id, long LegalEntityId, string Title, string Category, string Confidentiality, string? Description,
    int CurrentVersionNo, string Status, DateTime CreatedAt, long? CreatedBy)
{
    public DocumentDto ToDto(IReadOnlyList<DocumentVersionDto>? versions = null) =>
        new(Id, LegalEntityId, Title, Category, Confidentiality, Description, CurrentVersionNo, Status, CreatedAt, CreatedBy, versions);
}
public sealed record DocumentListQuery(string? Category, string? Search, int Page = 1, int PageSize = 50);
public sealed record DownloadLink(string Url, DateTime ExpiresAt, int VersionNo);
public sealed record DownloadFile(Stream Content, string FileName, string ContentType, long Length);

/// <summary>
/// Documents (06 §3.4, 01 §3 Platform.Documents). Rules:
///  • a document belongs to one legal entity (RLS); module records reference it by DocumentId;
///  • versions are append-only (V103 denies UPDATE/DELETE); content goes to <see cref="IFileStorage"/> under a fresh opaque key with its SHA-256;
///  • accepted types and size are checked on the bytes, not on the client's Content-Type (<see cref="FileTypePolicy"/>);
///  • classification: INTERNAL needs doc.document.view; LEGAL_CONFIDENTIAL also doc.document.confidential.view; PII also
///    crm.customer.pii.view (+ step-up). A class the user cannot read is neither listed nor uploadable by that user;
///  • with a malware scanner configured (ADR-057) every file is scanned before it is stored: infected ⇒ refused, scanner down ⇒ refused
///    (fail closed), clean ⇒ CLEAN. Without one, versions are stored as NOT_SCANNED and say so (never reported as clean);
///  • downloads only through a signed link valid a few minutes; issuing the link and the download are both audited.
/// </summary>
public sealed partial class DocumentService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IFileStorage storage, DownloadTokens tokens,
    DocumentOptions options, IAuditLog audit, IClock clock, IMalwareScanner? scanner = null) : RepositoryBase(db), IDocumentIntake, IDocumentContentReader
{
    public const string EntityName = "doc.Document";

    public async Task<DocumentDto> UploadAsync(UploadRequest r, FileUpload file, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.DocumentUpload);
        var legalEntityId = SingleLegalEntity();
        var title = (r.Title ?? "").Trim();
        if (title.Length is 0 or > 300) throw ValidationException.For("title", "Tiêu đề bắt buộc, tối đa 300 ký tự.");
        if (!DocumentCategories.All.Contains(r.Category ?? "")) throw ValidationException.For("category", "Nhóm tài liệu không hợp lệ.");
        var confidentiality = string.IsNullOrWhiteSpace(r.Confidentiality) ? "INTERNAL" : r.Confidentiality;
        if (!DocumentCategories.Confidentiality.Contains(confidentiality))
            throw ValidationException.For("confidentiality", "Mức bảo mật không hợp lệ.");
        if (r.Description is { Length: > 2000 }) throw ValidationException.For("description", "Mô tả tối đa 2000 ký tự.");
        EnsureCanRead(confidentiality);

        var stored = await StoreAsync(file, ct);
        return await Db.InTransactionAsync(async () =>
        {
            var id = await ScalarAsync<long>("""
                INSERT doc.Document (TenantId, LegalEntityId, Title, Category, Confidentiality, Description, CurrentVersionNo, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @legalEntityId, @title, @Category, @confidentiality, @Description, 1, @UserId);
                """, new { me.TenantId, legalEntityId, title, r.Category, confidentiality, r.Description, me.UserId });
            await InsertVersionAsync(id, 1, stored, r.ChangeNote);
            await audit.WriteAsync("UPLOAD", EntityName, id, after: new { title, r.Category, confidentiality, versionNo = 1, stored.FileName,
                stored.Size, sha256 = Convert.ToHexString(stored.Sha256) }, legalEntityId: legalEntityId, ct: ct);
            return await LoadDetailAsync(id);
        }, ct: ct);
    }

    /// <summary>
    /// Document intake for a module that has authorised the caller itself (ADR-075): no document permission is checked, but the legal entity
    /// must be one of the caller's (RLS applies too), the class is always INTERNAL, and the type / malware checks are the same as an upload.
    /// </summary>
    public async Task<StoredDocument> IntakeAsync(DocumentIntakeRequest r, CancellationToken ct = default)
    {
        if (!me.LegalEntityIds.Contains(r.LegalEntityId)) throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Không thuộc pháp nhân của bạn.");
        var title = (r.Title ?? "").Trim();
        if (title.Length is 0 or > 300) throw ValidationException.For("title", "Tiêu đề bắt buộc, tối đa 300 ký tự.");
        if (!DocumentCategories.All.Contains(r.Category ?? "")) throw ValidationException.For("category", "Nhóm tài liệu không hợp lệ.");
        // ADR-085: a module may store a file holding personal data (a generated contract) – only for a caller who may read PII files.
        var confidentiality = r.Confidentiality is "INTERNAL" or "PII" ? r.Confidentiality
            : throw ValidationException.For("confidentiality", "Chỉ nhận INTERNAL hoặc PII.");
        if (confidentiality == "PII")
        {
            try { permissions.Ensure(PlatformPermissions.CustomerPiiView); }   // a holder without recent step-up gets STEP_UP_REQUIRED
            catch (ForbiddenException)
            {
                throw new AccessDeniedException("DOC_PII_FORBIDDEN", "Cần quyền xem thông tin cá nhân khách hàng để lưu tài liệu chứa thông tin cá nhân.");
            }
        }
        var ext = Path.GetExtension(FileTypePolicy.SafeFileName(r.FileName ?? ""));
        if (!r.AllowedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            throw new PayloadRejectedException("DOC_FILE_TYPE_NOT_ALLOWED", $"Chỉ chấp nhận: {string.Join(", ", r.AllowedExtensions)}.", 415);
        if (r.ExistingDocumentId is { } existingId)
        {
            var existing = await FirstAsync<(long LegalEntityId, string Confidentiality, string Status)>(
                "SELECT LegalEntityId, Confidentiality, Status FROM doc.Document WHERE Id = @existingId AND IsDeleted = 0;", new { existingId });
            if (existing == default || existing.LegalEntityId != r.LegalEntityId || existing.Confidentiality != confidentiality || existing.Status != "ACTIVE")
                throw new NotFoundException("Tài liệu", existingId);
        }
        var stored = await StoreAsync(new FileUpload(r.FileName ?? "", r.Length, r.Content), ct, intakeTypes: true);
        var sha = Convert.ToHexString(stored.Sha256).ToLowerInvariant();
        return await Db.InTransactionAsync(async () =>
        {
            if (r.ExistingDocumentId is { } documentId)
            {
                var versionNo = await ScalarAsync<int>("""
                    UPDATE doc.Document SET CurrentVersionNo = CurrentVersionNo + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    OUTPUT inserted.CurrentVersionNo
                    WHERE Id = @documentId AND IsDeleted = 0 AND Status = 'ACTIVE';
                    """, new { documentId, me.UserId });
                if (versionNo == 0) throw new NotFoundException("Tài liệu", documentId);
                await InsertVersionAsync(documentId, versionNo, stored, null);
                await audit.WriteAsync("UPLOAD_VERSION", EntityName, documentId, after: new { versionNo, stored.FileName, stored.Size, sha256 = sha,
                    intake = true }, legalEntityId: r.LegalEntityId, ct: ct);
                return new StoredDocument(documentId, stored.FileName, stored.ContentType, stored.ScanStatus, versionNo, sha);
            }
            var id = await ScalarAsync<long>("""
                INSERT doc.Document (TenantId, LegalEntityId, Title, Category, Confidentiality, CurrentVersionNo, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @LegalEntityId, @title, @Category, @confidentiality, 1, @UserId);
                """, new { me.TenantId, r.LegalEntityId, title, r.Category, confidentiality, me.UserId });
            await InsertVersionAsync(id, 1, stored, null);
            await audit.WriteAsync("UPLOAD", EntityName, id, after: new { title, r.Category, confidentiality, versionNo = 1, stored.FileName,
                stored.Size, sha256 = sha, intake = true }, legalEntityId: r.LegalEntityId, ct: ct);
            return new StoredDocument(id, stored.FileName, stored.ContentType, stored.ScanStatus, 1, sha);
        }, ct: ct);
    }

    /// <summary>Bytes of one version (ADR-085 template files) – RLS limits it to the caller's tenant and legal entities.</summary>
    public async Task<byte[]> ReadAsync(long documentId, int versionNo, long maxBytes, CancellationToken ct = default)
    {
        var row = await FirstAsync<(string StorageKey, long FileSize)>("""
            SELECT v.StorageKey, v.FileSize FROM doc.DocumentVersion v JOIN doc.Document d ON d.Id = v.DocumentId
            WHERE d.Id = @documentId AND d.IsDeleted = 0 AND v.VersionNo = @versionNo;
            """, new { documentId, versionNo });
        if (row.StorageKey is null) throw new NotFoundException("Tài liệu", documentId);
        if (row.FileSize > maxBytes) throw new PayloadRejectedException("PAYLOAD_TOO_LARGE", $"Tệp vượt quá {maxBytes / (1024 * 1024)} MB.", 413);
        try
        {
            await using var content = await storage.OpenReadAsync(row.StorageKey, ct);
            using var ms = new MemoryStream();
            await content.CopyToAsync(ms, ct);
            return ms.ToArray();
        }
        catch (FileNotFoundException) { throw new UpstreamException("DOC_CONTENT_MISSING", "Không đọc được nội dung tệp. Vui lòng báo quản trị."); }
    }

    public async Task<DocumentDto> AddVersionAsync(long documentId, FileUpload file, string? changeNote, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.DocumentUpload);
        permissions.Ensure(PlatformPermissions.DocumentView);
        var doc = await LoadReadableAsync(documentId);
        if (doc.Status != "ACTIVE") throw new BusinessRuleException("DOC_ARCHIVED", "Tài liệu đã lưu trữ, không thêm phiên bản.");
        if (changeNote is { Length: > 500 }) throw ValidationException.For("changeNote", "Ghi chú tối đa 500 ký tự.");
        var stored = await StoreAsync(file, ct);
        return await Db.InTransactionAsync(async () =>
        {
            var versionNo = await ScalarAsync<int>("""
                UPDATE doc.Document SET CurrentVersionNo = CurrentVersionNo + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                OUTPUT inserted.CurrentVersionNo
                WHERE Id = @documentId AND IsDeleted = 0 AND Status = 'ACTIVE';
                """, new { documentId, me.UserId });
            if (versionNo == 0) throw new NotFoundException("Tài liệu", documentId);
            await InsertVersionAsync(documentId, versionNo, stored, changeNote);
            await audit.WriteAsync("UPLOAD_VERSION", EntityName, documentId, after: new { versionNo, stored.FileName, stored.Size,
                sha256 = Convert.ToHexString(stored.Sha256) }, legalEntityId: doc.LegalEntityId, ct: ct);
            return await LoadDetailAsync(documentId);
        }, ct: ct);
    }

    public async Task<PagedResult<DocumentDto>> ListAsync(DocumentListQuery q)
    {
        permissions.Ensure(PlatformPermissions.DocumentView);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var p = new { q.Category, Search = Like(q.Search), Classes = ReadableClasses(), Skip = (page - 1) * size, Take = size };
        const string where = """
            WHERE IsDeleted = 0 AND Confidentiality IN @Classes AND (@Category IS NULL OR Category = @Category)
              AND (@Search IS NULL OR Title LIKE @Search)
            """;
        var total = await ScalarAsync<int>($"SELECT COUNT(*) FROM doc.Document {where}", p);
        var items = (await QueryAsync<DocRow>($"""
            SELECT Id, LegalEntityId, Title, Category, Confidentiality, Description, CurrentVersionNo, Status, CreatedAt, CreatedBy
            FROM doc.Document {where}
            ORDER BY Id DESC OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY;
            """, p)).Select(d => d.ToDto()).ToList();
        return new PagedResult<DocumentDto>(items, page, size, total);
    }

    public Task<DocumentDto> GetAsync(long id)
    {
        permissions.Ensure(PlatformPermissions.DocumentView);
        return LoadDetailAsync(id);
    }

    private async Task<DocumentDto> LoadDetailAsync(long id)
    {
        var doc = await LoadReadableAsync(id);
        var versions = (await QueryAsync<VersionRow>("""
            SELECT VersionNo, FileName, ContentType, FileSize, Sha256, ScanStatus, ChangeNote, UploadedBy, CreatedAt
            FROM doc.DocumentVersion WHERE DocumentId = @id ORDER BY VersionNo DESC;
            """, new { id })).Select(v => v.ToDto()).ToList();
        return doc.ToDto(versions);
    }

    /// <summary>Returns a relative link (/api/v1/doc/files/{token}) – the client prefixes its own API origin.</summary>
    public async Task<DownloadLink> IssueDownloadLinkAsync(long id, int? versionNo, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.DocumentView);
        var doc = await LoadReadableAsync(id);
        var v = versionNo ?? doc.CurrentVersionNo;
        if (await ScalarAsync<int>("SELECT COUNT(*) FROM doc.DocumentVersion WHERE DocumentId = @id AND VersionNo = @v", new { id, v }) == 0)
            throw new NotFoundException("Phiên bản tài liệu", $"{id}/{v}");
        var expires = clock.UtcNow.AddMinutes(options.DownloadUrlMinutes);
        var token = tokens.Issue(new DownloadGrant(me.TenantId, me.UserId, doc.LegalEntityId, id, v, expires));
        await Db.InTransactionAsync(() => audit.WriteAsync("DOWNLOAD_URL_ISSUED", EntityName, id, after: new { versionNo = v, expiresAt = expires },
            legalEntityId: doc.LegalEntityId, ct: ct), ct: ct);
        return new DownloadLink($"/api/v1/doc/files/{token}", expires, v);
    }

    // ------------------------------------------------------------------ helpers

    private sealed record VersionRow(int VersionNo, string FileName, string ContentType, long FileSize, byte[] Sha256, string ScanStatus,
        string? ChangeNote, long UploadedBy, DateTime CreatedAt)
    {
        public DocumentVersionDto ToDto() => new(VersionNo, FileName, ContentType, FileSize, Convert.ToHexString(Sha256).ToLowerInvariant(),
            ScanStatus, ChangeNote, UploadedBy, CreatedAt);
    }

    private sealed record Stored(string Key, string FileName, string ContentType, long Size, byte[] Sha256, string ScanStatus);

    private long SingleLegalEntity() => me.LegalEntityIds.Count == 1
        ? me.LegalEntityIds[0]
        : throw new AccessDeniedException("LEGAL_ENTITY_REQUIRED", "Chọn đúng một pháp nhân (X-Legal-Entity-Id) để lưu tài liệu.");

    private List<string> ReadableClasses()
    {
        var classes = new List<string> { "INTERNAL" };
        if (permissions.Has(PlatformPermissions.DocumentConfidentialView)) classes.Add("LEGAL_CONFIDENTIAL");
        if (permissions.Has(PlatformPermissions.CustomerPiiView)) classes.Add("PII");
        return classes;
    }

    private void EnsureCanRead(string confidentiality)
    {
        switch (confidentiality)
        {
            case "LEGAL_CONFIDENTIAL": permissions.Ensure(PlatformPermissions.DocumentConfidentialView); break;
            case "PII": permissions.Ensure(PlatformPermissions.CustomerPiiView); break;
        }
    }

    /// <summary>Loads a document visible to the caller (RLS: tenant + working legal entities) whose class the caller may read; else 404.</summary>
    private async Task<DocRow> LoadReadableAsync(long id)
    {
        var doc = await FirstAsync<DocRow>("""
            SELECT Id, LegalEntityId, Title, Category, Confidentiality, Description, CurrentVersionNo, Status, CreatedAt, CreatedBy
            FROM doc.Document WHERE Id = @id AND IsDeleted = 0;
            """, new { id }) ?? throw new NotFoundException("Tài liệu", id);
        if (!ReadableClasses().Contains(doc.Confidentiality))
        {
            // Step-up still applies to a class the user holds; otherwise do not reveal the document exists.
            try { EnsureCanRead(doc.Confidentiality); }
            catch (ForbiddenException) { throw new NotFoundException("Tài liệu", id); }
        }
        return doc;
    }

    private async Task<Stored> StoreAsync(FileUpload file, CancellationToken ct, bool intakeTypes = false)
    {
        if (file.Length <= 0) throw ValidationException.For("file", "Tệp rỗng.");
        if (file.Length > options.MaxFileBytes)
            throw new PayloadRejectedException("PAYLOAD_TOO_LARGE", $"Tệp vượt quá {options.MaxFileBytes / (1024 * 1024)} MB.", 413);
        var fileName = FileTypePolicy.SafeFileName(file.FileName ?? "");
        if (fileName.Length == 0) throw ValidationException.For("file", "Thiếu tên tệp.");

        // Spool to a private temp file: hash while copying, enforce the size on the actual bytes, then check the signature (needs seeking).
        var temp = Path.Combine(Path.GetTempPath(), "lb-upload-" + Guid.NewGuid().ToString("N"));
        await using var spool = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
            FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await file.Content.ReadAsync(buffer, ct)) > 0)
        {
            total += read;
            if (total > options.MaxFileBytes)
                throw new PayloadRejectedException("PAYLOAD_TOO_LARGE", $"Tệp vượt quá {options.MaxFileBytes / (1024 * 1024)} MB.", 413);
            sha.AppendData(buffer, 0, read);
            await spool.WriteAsync(buffer.AsMemory(0, read), ct);
        }
        if (total == 0) throw ValidationException.For("file", "Tệp rỗng.");
        var contentType = FileTypePolicy.Classify(fileName, spool, intakeTypes)
            ?? throw new PayloadRejectedException("DOC_FILE_TYPE_NOT_ALLOWED",
                $"Loại tệp không được chấp nhận hoặc nội dung không khớp phần mở rộng. Chấp nhận: {string.Join(", ", FileTypePolicy.Extensions)}.", 415);

        var scanStatus = "NOT_SCANNED";
        if (scanner is not null)
        {
            spool.Position = 0;
            (ScanVerdict Verdict, string? Signature) verdict;
            try { verdict = await scanner.ScanAsync(spool, ct); }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                throw new PayloadRejectedException("DOC_SCAN_UNAVAILABLE", "Không kiểm tra được virus cho tệp lúc này; vui lòng thử lại sau.", 503);
            }
            if (verdict.Verdict == ScanVerdict.Infected)
            {
                await audit.WriteAsync("MALWARE_REJECTED", EntityName, null, after: new { fileName, signature = verdict.Signature }, ct: ct);
                throw new PayloadRejectedException("DOC_MALWARE_DETECTED", "Tệp chứa mã độc và đã bị từ chối.", 422);
            }
            scanStatus = "CLEAN";
        }

        var now = clock.UtcNow;
        var key = $"{me.TenantId}/{now:yyyy}/{now:MM}/{Guid.NewGuid():N}";
        spool.Position = 0;
        await storage.PutAsync(key, spool, contentType, ct);
        return new Stored(key, fileName, contentType, total, sha.GetHashAndReset(), scanStatus);
    }

    private Task InsertVersionAsync(long documentId, int versionNo, Stored s, string? changeNote) =>
        ExecAsync("""
            INSERT doc.DocumentVersion (TenantId, DocumentId, VersionNo, FileName, ContentType, FileSize, StorageKey, Sha256, ScanStatus, ChangeNote, UploadedBy)
            VALUES (@TenantId, @documentId, @versionNo, @FileName, @ContentType, @Size, @Key, @Sha256, @ScanStatus, @changeNote, @UserId);
            """, new { me.TenantId, documentId, versionNo, s.FileName, s.ContentType, s.Size, s.Key, s.Sha256, s.ScanStatus, changeNote, me.UserId });
}

/// <summary>
/// Serves a signed download link. Runs without a bearer token (the link is the credential), so it rebuilds the data context of the user
/// the link was issued to: RLS still limits the row to that tenant and legal entity. The download is audited for that user.
/// </summary>
public sealed class DocumentDownloads(DownloadTokens tokens, DbSessionFactory sessions, IFileStorage storage, IClock clock)
{
    public async Task<DownloadFile> OpenAsync(string token, string? correlationId, CancellationToken ct = default)
    {
        var g = tokens.Validate(token, clock.UtcNow)
            ?? throw new AccessDeniedException("DOC_LINK_INVALID", "Liên kết tải không hợp lệ hoặc đã hết hạn.");
        var context = DataContext.ForUser(g.TenantId, g.UserId, [g.LegalEntityId], correlationId);
        await using var db = sessions.Open(context);
        var row = await Dapper.SqlMapper.QueryFirstOrDefaultAsync<(string StorageKey, string FileName, string ContentType, long FileSize)>(db.Connection, """
            SELECT v.StorageKey, v.FileName, v.ContentType, v.FileSize
            FROM doc.DocumentVersion v JOIN doc.Document d ON d.Id = v.DocumentId
            WHERE d.Id = @DocumentId AND d.IsDeleted = 0 AND v.VersionNo = @VersionNo;
            """, new { g.DocumentId, g.VersionNo });
        if (row.StorageKey is null) throw new NotFoundException("Tài liệu", g.DocumentId);
        Stream content;
        try { content = await storage.OpenReadAsync(row.StorageKey, ct); }
        catch (FileNotFoundException) { throw new UpstreamException("DOC_CONTENT_MISSING", "Không đọc được nội dung tệp. Vui lòng báo quản trị."); }
        await db.InTransactionAsync(() => new AuditWriter(db, new FixedContext(context)).WriteAsync("DOWNLOAD", DocumentService.EntityName,
            g.DocumentId, after: new { versionNo = g.VersionNo }, legalEntityId: g.LegalEntityId, ct: ct), ct: ct);
        return new DownloadFile(content, row.FileName, row.ContentType, row.FileSize);
    }

    private sealed class FixedContext(DataContext c) : IDataContextAccessor { public DataContext Current => c; }
}

internal sealed class DocumentDirectory(IDbSession db) : RepositoryBase(db), IDocumentDirectory
{
    public Task<DocumentRef?> GetAsync(long documentId, CancellationToken ct = default) =>
        FirstAsync<DocumentRef>("""
            SELECT d.Id, d.LegalEntityId, d.Title, d.Category, d.Confidentiality, d.CurrentVersionNo, v.ScanStatus AS CurrentScanStatus
            FROM doc.Document d
            LEFT JOIN doc.DocumentVersion v ON v.DocumentId = d.Id AND v.VersionNo = d.CurrentVersionNo
            WHERE d.Id = @documentId AND d.IsDeleted = 0;
            """, new { documentId });
}

public static class DocumentServiceCollectionExtensions
{
    public static IServiceCollection AddLandBaseDocuments(this IServiceCollection services, DocumentOptions options)
    {
        options.Validate();
        services.AddSingleton(options);
        services.AddSingleton<DownloadTokens>();
        if (options.IsS3) services.AddSingleton<IFileStorage, S3FileStorage>();
        else services.AddSingleton<IFileStorage, LocalFileStorage>();
        if (!string.IsNullOrWhiteSpace(options.ClamAvHost)) services.AddSingleton<IMalwareScanner, ClamAvScanner>();
        services.AddScoped<DocumentService>();
        services.AddScoped<IDocumentIntake>(sp => sp.GetRequiredService<DocumentService>());
        services.AddScoped<IDocumentContentReader>(sp => sp.GetRequiredService<DocumentService>());
        services.AddSingleton<IDocxTemplateEngine, DocxTemplateEngine>();
        services.AddScoped<IDocumentDirectory, DocumentDirectory>();
        services.AddSingleton<DocumentDownloads>();
        services.AddSingleton<PublicDocumentShares>();
        return services;
    }
}
