using System.Text.RegularExpressions;
using LandBase.Modules.Legal.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Legal;

internal static class LegalText
{
    private static readonly Regex CodePattern = new("^[A-Z0-9][A-Z0-9_.-]{0,49}$", RegexOptions.CultureInvariant);

    public static string Code(string? value, string field)
    {
        var code = (value ?? "").Trim().ToUpperInvariant();
        if (!CodePattern.IsMatch(code)) throw ValidationException.For(field, "Mã chỉ gồm chữ, số, '_', '.', '-' (tối đa 50 ký tự).");
        return code;
    }

    public static string Text(string? value, string field, int max)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0 || text.Length > max) throw ValidationException.For(field, $"Bắt buộc, tối đa {max} ký tự.");
        return text;
    }

    public static string? Optional(string? value, string field, int max)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text.Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
        return text;
    }

    public static byte[] RowVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new RowVersionRequiredException();
        try { return Convert.FromBase64String(value); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "rowVersion không hợp lệ."); }
    }

    public static bool IsUniqueViolation(SqlException e) => e.Number is 2601 or 2627;
}

public static class LegalCatalog
{
    public static readonly IReadOnlySet<string> TypeCategories = new HashSet<string>(StringComparer.Ordinal)
        { "INVESTMENT", "LAND", "PLANNING", "CONSTRUCTION", "ENVIRONMENT", "FIRE", "SALES_ELIGIBILITY", "GUARANTEE", "CERTIFICATE", "OTHER" };
    public static readonly IReadOnlySet<string> DocumentStatuses = new HashSet<string>(StringComparer.Ordinal)
        { "DRAFT", "VERIFIED", "EXPIRED", "SUPERSEDED", "REVOKED" };
}

public sealed record DocTypeRequest(string? TypeCode, string? TypeName, string? Category, bool? HasExpiry, string? Status, string? RowVersion = null);
public sealed record DocTypeDto(long Id, string TypeCode, string TypeName, string Category, bool HasExpiry, string Status, string RowVersion);

public sealed record LegalDocumentRequest(long? ProjectId, long? SubdivisionId, long? TypeId, string? DocumentNo, string? IssuedBy, DateOnly? IssuedDate,
    DateOnly? EffectiveFrom, DateOnly? ExpiryDate, string? Summary, long? DocumentId, string? RowVersion = null);
public sealed record LegalDocumentActionRequest(string? Reason, string? RowVersion, long? SupersededById = null);
public sealed record LegalDocumentListQuery(long? ProjectId, long? SubdivisionId, string? Status, long? TypeId, int? ExpiringWithinDays, string? Search,
    int Page = 1, int PageSize = 50);

public sealed record LegalDocumentDto(long Id, long LegalEntityId, long ProjectId, long? SubdivisionId, long TypeId, string TypeCode, string TypeName,
    string Category, string DocumentNo, string IssuedBy, DateOnly IssuedDate, DateOnly? EffectiveFrom, DateOnly? ExpiryDate, string? Summary,
    long? DocumentId, string Status, long? VerifiedBy, DateTime? VerifiedAt, long? SupersededById, long? CreatedBy, DateTime CreatedAt,
    bool IsExpired, int? DaysToExpiry, bool Masked, string RowVersion);

/// <summary>
/// M05 legal documents (06 §3.6): the evidence a sales gate rests on. A document is entered as DRAFT with its stored file (doc.Document),
/// then VERIFIED by a second person; from then on its content is frozen (V106 trigger) – a correction is a new document that supersedes it.
/// Every query is limited by row-level security and by the project data scope of the permission used.
/// </summary>
public sealed class LegalDocumentService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access,
    IProjectDirectory projects, IDocumentDirectory documents, IAuditLog audit, IClock clock, IPermissionDirectory holders, INotificationSink notify)
    : RepositoryBase(db)
{
    public const string EntityName = "lgl.LegalDocument";

    // ------------------------------------------------------------------ document types

    public async Task<IReadOnlyList<DocTypeDto>> ListTypesAsync()
    {
        permissions.Ensure(LegalPermissions.DocumentView);
        return (await QueryAsync<TypeRow>("""
            SELECT Id, TypeCode, TypeName, Category, HasExpiry, Status, RowVersion FROM lgl.LegalDocumentType WHERE IsDeleted = 0 ORDER BY TypeCode;
            """)).Select(t => t.ToDto()).ToList();
    }

    public async Task<DocTypeDto> SaveTypeAsync(long? id, DocTypeRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.DocTypeManage);
        var code = LegalText.Code(r.TypeCode, "typeCode");
        var name = LegalText.Text(r.TypeName, "typeName", 255);
        var category = (r.Category ?? "").Trim().ToUpperInvariant();
        if (!LegalCatalog.TypeCategories.Contains(category)) throw ValidationException.For("category", "Nhóm loại giấy tờ không hợp lệ.");
        var status = string.IsNullOrWhiteSpace(r.Status) ? "ACTIVE" : r.Status.Trim().ToUpperInvariant();
        if (status is not ("ACTIVE" or "INACTIVE")) throw ValidationException.For("status", "ACTIVE hoặc INACTIVE.");
        var p = new { code, name, category, HasExpiry = r.HasExpiry ?? false, status, me.TenantId, me.UserId };
        return await Db.InTransactionAsync(async () =>
        {
            long typeId;
            try
            {
                if (id is null)
                {
                    typeId = await ScalarAsync<long>("""
                        INSERT lgl.LegalDocumentType (TenantId, TypeCode, TypeName, Category, HasExpiry, Status, CreatedBy)
                        OUTPUT inserted.Id VALUES (@TenantId, @code, @name, @category, @HasExpiry, @status, @UserId);
                        """, p);
                    await audit.WriteAsync("CREATE", "lgl.LegalDocumentType", typeId, after: p, ct: ct);
                }
                else
                {
                    typeId = id.Value;
                    var rowVersion = LegalText.RowVersion(r.RowVersion);
                    var before = await FirstAsync<TypeRow>("""
                        SELECT Id, TypeCode, TypeName, Category, HasExpiry, Status, RowVersion FROM lgl.LegalDocumentType WHERE Id = @typeId AND IsDeleted = 0;
                        """, new { typeId }) ?? throw new NotFoundException("Loại giấy tờ pháp lý", typeId);
                    if (before.TypeCode != code && await ScalarAsync<int>("SELECT COUNT(*) FROM lgl.LegalDocument WHERE TypeId = @typeId", new { typeId }) > 0)
                        throw new BusinessRuleException("LGL_TYPE_IN_USE", "Loại giấy tờ đã được dùng, không đổi mã.");
                    var n = await ExecAsync("""
                        UPDATE lgl.LegalDocumentType SET TypeCode = @code, TypeName = @name, Category = @category, HasExpiry = @HasExpiry, Status = @status,
                            UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @typeId AND IsDeleted = 0 AND RowVersion = @rowVersion;
                        """, new { p.code, p.name, p.category, p.HasExpiry, p.status, p.UserId, typeId, rowVersion });
                    if (n == 0) throw new ConcurrencyConflictException();
                    await audit.WriteAsync("UPDATE", "lgl.LegalDocumentType", typeId, before: before.ToDto(), after: p, ct: ct);
                }
            }
            catch (SqlException e) when (LegalText.IsUniqueViolation(e))
            {
                throw new ConflictException($"Mã loại giấy tờ '{code}' đã tồn tại.", "LGL_CODE_DUPLICATE");
            }
            return (await FirstAsync<TypeRow>("""
                SELECT Id, TypeCode, TypeName, Category, HasExpiry, Status, RowVersion FROM lgl.LegalDocumentType WHERE Id = @typeId;
                """, new { typeId }))!.ToDto();
        }, ct: ct);
    }

    // ------------------------------------------------------------------ documents

    public async Task<PagedResult<LegalDocumentDto>> ListAsync(LegalDocumentListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.DocumentView);
        var scope = await access.ForPermissionAsync(LegalPermissions.DocumentView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        if (scope.IsEmpty) return new PagedResult<LegalDocumentDto>([], page, size, 0);
        var status = q.Status?.Trim().ToUpperInvariant();
        if (status is not null && !LegalCatalog.DocumentStatuses.Contains(status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var today = clock.BusinessToday;
        var p = new
        {
            q.ProjectId, q.SubdivisionId, status, q.TypeId, Search = Like(q.Search), All = scope.All, Ids = scope.ProjectIds.DefaultIfEmpty(0).ToArray(),
            ExpiringBefore = q.ExpiringWithinDays is { } d ? today.AddDays(Math.Clamp(d, 0, 3650)) : (DateOnly?)null, Skip = (page - 1) * size, Take = size,
        };
        const string where = """
            WHERE d.IsDeleted = 0 AND (@All = 1 OR d.ProjectId IN @Ids)
              AND (@ProjectId IS NULL OR d.ProjectId = @ProjectId) AND (@SubdivisionId IS NULL OR d.SubdivisionId = @SubdivisionId)
              AND (@status IS NULL OR d.Status = @status) AND (@TypeId IS NULL OR d.TypeId = @TypeId)
              AND (@ExpiringBefore IS NULL OR (d.ExpiryDate IS NOT NULL AND d.ExpiryDate <= @ExpiringBefore AND d.Status IN ('VERIFIED', 'EXPIRED')))
              AND (@Search IS NULL OR d.DocumentNo LIKE @Search OR d.IssuedBy LIKE @Search OR t.TypeName LIKE @Search)
            """;
        var total = await ScalarAsync<int>($"SELECT COUNT(*) FROM lgl.LegalDocument d JOIN lgl.LegalDocumentType t ON t.Id = d.TypeId {where}", p);
        var rows = (await QueryAsync<DocRow>($"""
            {DocSelect} {where}
            ORDER BY d.ProjectId, t.TypeCode, d.IssuedDate DESC, d.Id OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY;
            """, p)).ToList();
        return new PagedResult<LegalDocumentDto>(await ToDtosAsync(rows, ct), page, size, total);
    }

    public async Task<LegalDocumentDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.DocumentView);
        var row = await LoadAsync(id, LegalPermissions.DocumentView, ct);
        return (await ToDtosAsync([row], ct))[0];
    }

    public async Task<LegalDocumentDto> CreateAsync(LegalDocumentRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.DocumentManage);
        var projectId = r.ProjectId ?? throw ValidationException.For("projectId", "Bắt buộc.");
        var project = await ProjectInScopeAsync(projectId, LegalPermissions.DocumentManage, ct);
        var v = await ValidateAsync(r, project, ct);
        return await Db.InTransactionAsync(async () =>
        {
            var id = await ScalarAsync<long>("""
                INSERT lgl.LegalDocument (TenantId, LegalEntityId, ProjectId, SubdivisionId, TypeId, DocumentNo, IssuedBy, IssuedDate, EffectiveFrom,
                    ExpiryDate, Summary, DocumentId, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @LegalEntityId, @ProjectId, @SubdivisionId, @TypeId, @DocumentNo, @IssuedBy, @IssuedDate, @EffectiveFrom,
                    @ExpiryDate, @Summary, @DocumentId, @UserId);
                """, new
            {
                me.TenantId, project.LegalEntityId, ProjectId = project.Id, v.SubdivisionId, v.TypeId, v.DocumentNo, v.IssuedBy, v.IssuedDate,
                v.EffectiveFrom, v.ExpiryDate, v.Summary, v.DocumentId, me.UserId,
            });
            await audit.WriteAsync("CREATE", EntityName, id, after: v, legalEntityId: project.LegalEntityId, ct: ct);
            return (await ToDtosAsync([await RowAsync(id)], ct))[0];
        }, ct: ct);
    }

    /// <summary>Only a DRAFT can be edited (the trigger refuses any content change after verification).</summary>
    public async Task<LegalDocumentDto> UpdateAsync(long id, LegalDocumentRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.DocumentManage);
        var rowVersion = LegalText.RowVersion(r.RowVersion);
        var before = await LoadAsync(id, LegalPermissions.DocumentManage, ct);
        if (before.Status != "DRAFT")
            throw new BusinessRuleException("LGL_DOCUMENT_IMMUTABLE", "Giấy tờ đã xác minh không sửa được; hãy nhập giấy tờ mới thay thế.");
        if (r.ProjectId is { } pid && pid != before.ProjectId) throw ValidationException.For("projectId", "Không đổi dự án của giấy tờ.");
        var project = await projects.GetProjectAsync(before.ProjectId, ct) ?? throw new NotFoundException("Dự án", before.ProjectId);
        var v = await ValidateAsync(r, project, ct);
        return await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE lgl.LegalDocument SET SubdivisionId = @SubdivisionId, TypeId = @TypeId, DocumentNo = @DocumentNo, IssuedBy = @IssuedBy,
                    IssuedDate = @IssuedDate, EffectiveFrom = @EffectiveFrom, ExpiryDate = @ExpiryDate, Summary = @Summary, DocumentId = @DocumentId,
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND IsDeleted = 0 AND Status = 'DRAFT' AND RowVersion = @rowVersion;
                """, new
            {
                v.SubdivisionId, v.TypeId, v.DocumentNo, v.IssuedBy, v.IssuedDate, v.EffectiveFrom, v.ExpiryDate, v.Summary, v.DocumentId, me.UserId,
                id, rowVersion,
            });
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", EntityName, id, before: before, after: v, legalEntityId: before.LegalEntityId, ct: ct);
            return (await ToDtosAsync([await RowAsync(id)], ct))[0];
        }, ct: ct);
    }

    public async Task DeleteDraftAsync(long id, string? rowVersionText, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.DocumentManage);
        var rowVersion = LegalText.RowVersion(rowVersionText);
        var before = await LoadAsync(id, LegalPermissions.DocumentManage, ct);
        if (before.Status != "DRAFT") throw new BusinessRuleException("LGL_DOCUMENT_IMMUTABLE", "Chỉ xóa được giấy tờ nháp.");
        await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE lgl.LegalDocument SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND IsDeleted = 0 AND Status = 'DRAFT' AND RowVersion = @rowVersion;
                """, new { id, rowVersion, me.UserId });
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("DELETE", EntityName, id, before: before, legalEntityId: before.LegalEntityId, ct: ct);
        }, ct: ct);
    }

    /// <summary>A second person checks the document against its file and confirms it (never the person who entered it; a person, not AI).</summary>
    public async Task<LegalDocumentDto> VerifyAsync(long id, LegalDocumentActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.DocumentVerify);
        var rowVersion = LegalText.RowVersion(r.RowVersion);
        var before = await LoadAsync(id, LegalPermissions.DocumentVerify, ct);
        if (before.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ xác minh được giấy tờ nháp.");
        if (before.CreatedBy == me.UserId)
            throw new BusinessRuleException("LGL_SAME_VERIFIER", "Người nhập giấy tờ không tự xác minh; cần người thứ hai.");
        if (before.ExpiryDate is { } e && e < clock.BusinessToday)
            throw new BusinessRuleException("LGL_DOCUMENT_EXPIRED", "Giấy tờ đã hết hiệu lực, không xác minh.");
        var file = await documents.GetAsync(before.DocumentId, ct);
        if (file is null || file.CurrentVersionNo < 1)
            throw new BusinessRuleException("LGL_DOCUMENT_FILE_MISSING", "Giấy tờ chưa có tệp bản scan/bản chính để đối chiếu.");
        return await TransitionAsync(before, rowVersion, "VERIFY", "VERIFIED", r.Reason, null, ct);
    }

    /// <summary>Revoked by the authority (or found invalid): every sales-gate item resting on it stops counting at once.</summary>
    public async Task<LegalDocumentDto> RevokeAsync(long id, LegalDocumentActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.DocumentVerify);
        var rowVersion = LegalText.RowVersion(r.RowVersion);
        var reason = LegalText.Text(r.Reason, "reason", 1000);
        var before = await LoadAsync(id, LegalPermissions.DocumentVerify, ct);
        if (before.Status is not ("VERIFIED" or "EXPIRED")) throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ thu hồi giấy tờ đã xác minh.");
        var result = await TransitionAsync(before, rowVersion, "REVOKE", "REVOKED", reason, null, ct);
        await AlertOpenGatesAsync(before, "thu hồi", ct);
        return result;
    }

    /// <summary>
    /// ADR-115: a revoked document that an open sales gate rests on lowers that gate's effective level at once (ISalesGateEligibility); the people
    /// who can submit or approve a gate decision are told so they can close/narrow the gate formally. The gate itself is never moved here.
    /// </summary>
    private async Task AlertOpenGatesAsync(DocRow d, string what, CancellationToken ct)
    {
        var sids = (await QueryAsync<long>("""
            SELECT DISTINCT SubdivisionId FROM lgl.SalesGateCheck WHERE LegalDocumentId = @Id AND Status = 'SATISFIED' AND IsDeleted = 0;
            """, new { d.Id })).ToList();
        var open = new List<string>();
        foreach (var sid in sids)
            if (await projects.GetSubdivisionAsync(sid, ct) is { } s && s.SalesGateLevel != "CLOSED") open.Add(s.SubdivisionCode);
        if (open.Count == 0) return;
        var to = new HashSet<long>(await holders.UsersHoldingAsync(LegalPermissions.SalesGateSubmit, d.LegalEntityId, null, ct));
        to.UnionWith(await holders.UsersHoldingAsync(LegalPermissions.SalesGateApprove, d.LegalEntityId, null, ct));
        if (to.Count == 0) return;
        await notify.NotifyAsync(to, "LEGAL_GATE_AT_RISK", $"Giấy tờ pháp lý bị {what}: {d.TypeName} {d.DocumentNo}",
            $"Cổng bán hàng của phân khu {string.Join(", ", open)} đang dựa trên giấy tờ này: mức bán hiệu lực đã bị hạ; trình quyết định thu hẹp/đóng cổng hoặc bổ sung hồ sơ.",
            EntityName, d.Id, ct);
    }

    /// <summary>Replaced by a newer verified document of the same project and type (e.g. an amended permit).</summary>
    public async Task<LegalDocumentDto> SupersedeAsync(long id, LegalDocumentActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.DocumentVerify);
        var rowVersion = LegalText.RowVersion(r.RowVersion);
        var before = await LoadAsync(id, LegalPermissions.DocumentVerify, ct);
        if (before.Status is not ("VERIFIED" or "EXPIRED")) throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ thay thế giấy tờ đã xác minh.");
        var newId = r.SupersededById ?? throw ValidationException.For("supersededById", "Bắt buộc: giấy tờ thay thế.");
        var replacement = await RowOrNullAsync(newId) ?? throw new NotFoundException("Giấy tờ thay thế", newId);
        if (replacement.Id == before.Id || replacement.ProjectId != before.ProjectId || replacement.TypeId != before.TypeId || replacement.Status != "VERIFIED")
            throw new BusinessRuleException("LGL_SUPERSEDE_INVALID", "Giấy tờ thay thế phải cùng dự án, cùng loại và đã được xác minh.");
        return await TransitionAsync(before, rowVersion, "SUPERSEDE", "SUPERSEDED", r.Reason, newId, ct);
    }

    private async Task<LegalDocumentDto> TransitionAsync(DocRow before, byte[] rowVersion, string action, string status, string? reason, long? supersededById,
        CancellationToken ct) =>
        await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE lgl.LegalDocument
                SET Status = @status,
                    VerifiedBy = CASE WHEN @status = 'VERIFIED' THEN @UserId ELSE VerifiedBy END,
                    VerifiedAt = CASE WHEN @status = 'VERIFIED' THEN SYSUTCDATETIME() ELSE VerifiedAt END,
                    SupersededById = COALESCE(@supersededById, SupersededById), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @Id AND IsDeleted = 0 AND Status = @Status0 AND RowVersion = @rowVersion;
                """, new { status, me.UserId, supersededById, before.Id, Status0 = before.Status, rowVersion });
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync(action, EntityName, before.Id, before: new { before.Status }, after: new { Status = status, reason, supersededById },
                legalEntityId: before.LegalEntityId, ct: ct);
            return (await ToDtosAsync([await RowAsync(before.Id)], ct))[0];
        }, ct: ct);

    // ------------------------------------------------------------------ helpers

    internal const string DocSelect = """
        SELECT d.Id, d.LegalEntityId, d.ProjectId, d.SubdivisionId, d.TypeId, t.TypeCode, t.TypeName, t.Category, d.DocumentNo, d.IssuedBy, d.IssuedDate,
               d.EffectiveFrom, d.ExpiryDate, d.Summary, d.DocumentId, d.Status, d.VerifiedBy, d.VerifiedAt, d.SupersededById, d.CreatedBy, d.CreatedAt,
               d.RowVersion
        FROM lgl.LegalDocument d JOIN lgl.LegalDocumentType t ON t.Id = d.TypeId
        """;

    private async Task<DocRow?> RowOrNullAsync(long id) => await FirstAsync<DocRow>($"{DocSelect} WHERE d.Id = @id AND d.IsDeleted = 0;", new { id });
    private async Task<DocRow> RowAsync(long id) => await RowOrNullAsync(id) ?? throw new NotFoundException("Giấy tờ pháp lý", id);

    private async Task<DocRow> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var row = await RowOrNullAsync(id) ?? throw new NotFoundException("Giấy tờ pháp lý", id);
        if (!(await access.ForPermissionAsync(permission, ct)).Allows(row.ProjectId)) throw new NotFoundException("Giấy tờ pháp lý", id);
        return row;
    }

    private async Task<ProjectInfo> ProjectInScopeAsync(long projectId, string permission, CancellationToken ct)
    {
        var project = await projects.GetProjectAsync(projectId, ct);
        if (project is null || !(await access.ForPermissionAsync(permission, ct)).Allows(projectId)) throw new NotFoundException("Dự án", projectId);
        return project;
    }

    private sealed record Validated(long? SubdivisionId, long TypeId, string DocumentNo, string IssuedBy, DateOnly IssuedDate, DateOnly? EffectiveFrom,
        DateOnly? ExpiryDate, string? Summary, long DocumentId);

    private async Task<Validated> ValidateAsync(LegalDocumentRequest r, ProjectInfo project, CancellationToken ct)
    {
        var typeId = r.TypeId ?? throw ValidationException.For("typeId", "Bắt buộc.");
        var type = await FirstAsync<TypeRow>("""
            SELECT Id, TypeCode, TypeName, Category, HasExpiry, Status, RowVersion FROM lgl.LegalDocumentType WHERE Id = @typeId AND IsDeleted = 0;
            """, new { typeId });
        if (type is null || type.Status != "ACTIVE") throw ValidationException.For("typeId", "Loại giấy tờ không tồn tại hoặc đã ngừng dùng.");
        var issued = r.IssuedDate ?? throw ValidationException.For("issuedDate", "Bắt buộc.");
        if (issued > clock.BusinessToday) throw ValidationException.For("issuedDate", "Ngày cấp không ở tương lai.");
        if (r.EffectiveFrom is { } ef && ef < issued) throw ValidationException.For("effectiveFrom", "Ngày hiệu lực không trước ngày cấp.");
        if (r.ExpiryDate is { } ex && ex < issued) throw ValidationException.For("expiryDate", "Ngày hết hạn không trước ngày cấp.");
        if (type.HasExpiry && r.ExpiryDate is null) throw ValidationException.For("expiryDate", "Loại giấy tờ này có thời hạn: nhập ngày hết hạn.");
        if (r.SubdivisionId is { } sid)
        {
            var s = await projects.GetSubdivisionAsync(sid, ct);
            if (s is null || s.ProjectId != project.Id) throw ValidationException.For("subdivisionId", "Phân khu không thuộc dự án.");
        }
        var documentId = r.DocumentId ?? throw ValidationException.For("documentId", "Bắt buộc: tệp giấy tờ đã tải lên kho tài liệu.");
        var file = await documents.GetAsync(documentId, ct);
        if (file is null) throw ValidationException.For("documentId", "Tài liệu không tồn tại.");
        if (file.LegalEntityId != project.LegalEntityId) throw ValidationException.For("documentId", "Tài liệu thuộc pháp nhân khác với dự án.");
        if (file.Category != "LEGAL") throw ValidationException.For("documentId", "Tài liệu phải thuộc nhóm LEGAL.");
        return new Validated(r.SubdivisionId, typeId, LegalText.Text(r.DocumentNo, "documentNo", 100), LegalText.Text(r.IssuedBy, "issuedBy", 255),
            issued, r.EffectiveFrom, r.ExpiryDate, LegalText.Optional(r.Summary, "summary", 2000), documentId);
    }

    /// <summary>Documents stored as LEGAL_CONFIDENTIAL keep their summary and file link hidden without lgl.document.confidential.view.</summary>
    private async Task<IReadOnlyList<LegalDocumentDto>> ToDtosAsync(IReadOnlyList<DocRow> rows, CancellationToken ct)
    {
        var canSeeConfidential = permissions.Has(LegalPermissions.DocumentConfidentialView);
        var today = clock.BusinessToday;
        var list = new List<LegalDocumentDto>(rows.Count);
        foreach (var r in rows)
        {
            var masked = false;
            if (!canSeeConfidential)
            {
                var file = await documents.GetAsync(r.DocumentId, ct);
                masked = file is null || file.Confidentiality == "LEGAL_CONFIDENTIAL";
            }
            int? days = r.ExpiryDate is { } e ? e.DayNumber - today.DayNumber : null;
            list.Add(new LegalDocumentDto(r.Id, r.LegalEntityId, r.ProjectId, r.SubdivisionId, r.TypeId, r.TypeCode, r.TypeName, r.Category, r.DocumentNo,
                r.IssuedBy, r.IssuedDate, r.EffectiveFrom, r.ExpiryDate, masked ? null : r.Summary, masked ? null : r.DocumentId, r.Status, r.VerifiedBy,
                r.VerifiedAt, r.SupersededById, r.CreatedBy, r.CreatedAt, days < 0, days, masked, Convert.ToBase64String(r.RowVersion)));
        }
        return list;
    }

    internal sealed record TypeRow(long Id, string TypeCode, string TypeName, string Category, bool HasExpiry, string Status, byte[] RowVersion)
    {
        public DocTypeDto ToDto() => new(Id, TypeCode, TypeName, Category, HasExpiry, Status, Convert.ToBase64String(RowVersion));
    }

    internal sealed record DocRow(long Id, long LegalEntityId, long ProjectId, long? SubdivisionId, long TypeId, string TypeCode, string TypeName,
        string Category, string DocumentNo, string IssuedBy, DateOnly IssuedDate, DateOnly? EffectiveFrom, DateOnly? ExpiryDate, string? Summary,
        long DocumentId, string Status, long? VerifiedBy, DateTime? VerifiedAt, long? SupersededById, long? CreatedBy, DateTime CreatedAt,
        byte[] RowVersion);
}
