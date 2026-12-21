using LandBase.Modules.Land.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Land;

public sealed record ParcelInput(long? LegalEntityId, string? ParcelCode, string? ParcelName, long? ProjectId, string? Province, string? District, string? Ward,
    string? Address, string? MapSheetNo, string? ParcelNo, decimal? AreaM2, string? LandUsePurpose, string? UseTerm, string? CertificateNo,
    long? CertificateDocumentId, string? Note, string? RowVersion = null, string? ProvinceCode = null, string? CommuneCode = null);
public sealed record ParcelAction(string? RowVersion, string? Reason = null);
public sealed record ParcelDto(long Id, long LegalEntityId, string ParcelCode, string ParcelName, long? ProjectId, string Province, string? District, string? Ward,
    string? ProvinceCode, string? CommuneCode, string? Address, string? MapSheetNo, string? ParcelNo, decimal AreaM2, string LandUsePurpose, string? UseTerm, string? CertificateNo,
    long? CertificateDocumentId, string LegalStatus, long? VerifiedBy, DateTime? VerifiedAt, string? Note, string? StatusReason, long? CreatedBy,
    DateTime CreatedAt, string RowVersion)
{
    /// <summary>ADR-093: the optional codes checked against the administrative unit list in force (NONE / VALID / INVALID).</summary>
    public string? AddressCodeStatus { get; init; }
    public string? AddressCodeProblem { get; init; }
}

/// <summary>
/// Land parcels of M03 slice 1 (ADR-035). Legal data (sheet / parcel no., area, purpose, term, certificate) is typed by one person and verified by
/// another against the original certificate (step-up); changing verified legal data sends the parcel back to UNVERIFIED. A parcel can be marked
/// DISPUTED with a reason. The system never concludes on legal eligibility itself (BQ-150).
/// </summary>
public sealed class ParcelService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectDirectory projects, IDocumentDirectory documents,
    IAuditLog audit, IAdministrativeUnits adminUnits) : RepositoryBase(db)
{
    public const string Entity = "land.Parcel";

    public async Task<ParcelDto> CreateAsync(ParcelInput r, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.ParcelManage);
        var le = r.LegalEntityId is { } x
            ? me.LegalEntityIds.Contains(x) ? x : throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân không thuộc ngữ cảnh làm việc.")
            : me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : throw ValidationException.For("legalEntityId", "Chọn pháp nhân.");
        var code = Input.Code(r.ParcelCode, "parcelCode");
        var v = await ValidateAsync(le, r, ct);
        var id = await Db.InTransactionAsync(async () =>
        {
            try
            {
                var newId = await ScalarAsync<long>("""
                    INSERT INTO land.Parcel (TenantId, LegalEntityId, ParcelCode, ParcelName, ProjectId, Province, District, Ward, ProvinceCode, CommuneCode, Address, MapSheetNo, ParcelNo, AreaM2,
                        LandUsePurpose, UseTerm, CertificateNo, CertificateDocumentId, Note, LegalStatus, CreatedBy)
                    VALUES (@TenantId, @le, @code, @Name, @ProjectId, @Province, @District, @Ward, @ProvinceCode, @CommuneCode, @Address, @MapSheetNo, @ParcelNo, @Area, @Purpose, @UseTerm,
                        @CertificateNo, @CertificateDocumentId, @Note, 'UNVERIFIED', @UserId);
                    SELECT CAST(SCOPE_IDENTITY() AS bigint);
                    """, new { me.TenantId, le, code, v.Name, r.ProjectId, v.Province, v.District, v.Ward, v.ProvinceCode, v.CommuneCode, v.Address, v.MapSheetNo, v.ParcelNo, v.Area, v.Purpose,
                    v.UseTerm, v.CertificateNo, r.CertificateDocumentId, v.Note, me.UserId });
                await audit.WriteAsync("CREATE", Entity, newId, after: new { code, v.Name, v.Area, v.Purpose }, legalEntityId: le, ct: ct);
                return newId;
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException($"Mã thửa đất {code} đã tồn tại.", "LAND_PARCEL_EXISTS");   // A02: arguments were swapped (code was returned as message)
            }
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Changes the data; if legal fields of a VERIFIED parcel change, the parcel goes back to UNVERIFIED (verification is redone).</summary>
    public async Task<ParcelDto> UpdateAsync(long id, ParcelInput r, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.ParcelManage);
        var rv = RowVersion(r.RowVersion);
        var p = await GetAsync(id, ct);
        var v = await ValidateAsync(p.LegalEntityId, r, ct);
        var legalChanged = v.Area != p.AreaM2 || v.Purpose != p.LandUsePurpose || v.CertificateNo != p.CertificateNo || r.CertificateDocumentId != p.CertificateDocumentId
            || v.UseTerm != p.UseTerm || v.MapSheetNo != p.MapSheetNo || v.ParcelNo != p.ParcelNo;
        var status = p.LegalStatus == "VERIFIED" && legalChanged ? "UNVERIFIED" : p.LegalStatus;
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE land.Parcel SET ParcelName = @Name, ProjectId = @ProjectId, Province = @Province, District = @District, Ward = @Ward,
                        ProvinceCode = @ProvinceCode, CommuneCode = @CommuneCode, Address = @Address,
                        MapSheetNo = @MapSheetNo, ParcelNo = @ParcelNo, AreaM2 = @Area, LandUsePurpose = @Purpose, UseTerm = @UseTerm, CertificateNo = @CertificateNo,
                        CertificateDocumentId = @CertificateDocumentId, Note = @Note, LegalStatus = @status,
                        VerifiedBy = CASE WHEN @status = 'VERIFIED' THEN VerifiedBy END, VerifiedAt = CASE WHEN @status = 'VERIFIED' THEN VerifiedAt END,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND CAST(RowVersion AS bigint) = @rv;
                    """, new { v.Name, r.ProjectId, v.Province, v.District, v.Ward, v.ProvinceCode, v.CommuneCode, v.Address, v.MapSheetNo, v.ParcelNo, v.Area, v.Purpose, v.UseTerm, v.CertificateNo,
                    r.CertificateDocumentId, v.Note, status, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", Entity, id, before: new { p.AreaM2, p.LandUsePurpose, p.CertificateNo, p.LegalStatus },
                after: new { v.Area, v.Purpose, v.CertificateNo, LegalStatus = status }, legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>UNVERIFIED / DISPUTED → VERIFIED by someone other than the author, with the certificate document attached.</summary>
    public async Task<ParcelDto> VerifyAsync(long id, ParcelAction r, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.ParcelVerify);
        var rv = RowVersion(r.RowVersion);
        var p = await GetAsync(id, ct);
        if (p.LegalStatus == "VERIFIED") throw new BusinessRuleException("INVALID_TRANSITION", "Thửa đất đã được xác minh.");
        if (p.CreatedBy == me.UserId) throw new BusinessRuleException("LAND_SELF_VERIFY", "Người nhập không tự xác minh.");
        if (p.CertificateDocumentId is null) throw new BusinessRuleException("LAND_CERTIFICATE_REQUIRED", "Cần đính kèm bản scan giấy chứng nhận / quyết định giao đất.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE land.Parcel SET LegalStatus = 'VERIFIED', VerifiedBy = @UserId, VerifiedAt = SYSUTCDATETIME(), StatusReason = @reason,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND LegalStatus <> 'VERIFIED' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { me.UserId, reason = Input.Optional(r.Reason, "reason", 1000), id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("VERIFY", Entity, id, before: new { p.LegalStatus }, after: new { LegalStatus = "VERIFIED" }, legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<ParcelDto> MarkDisputedAsync(long id, ParcelAction r, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.ParcelVerify);
        var rv = RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var p = await GetAsync(id, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE land.Parcel SET LegalStatus = 'DISPUTED', VerifiedBy = NULL, VerifiedAt = NULL, StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND CAST(RowVersion AS bigint) = @rv;
                    """, new { reason, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("DISPUTE", Entity, id, before: new { p.LegalStatus }, after: new { LegalStatus = "DISPUTED", reason }, legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<ParcelDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.ParcelView);
        var p = await FirstAsync<ParcelDto>(Select + " WHERE p.Id = @id AND p.IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Thửa đất", id);
        return (await WithAddressAsync([p], ct))[0];
    }

    public async Task<IReadOnlyList<ParcelDto>> ListAsync(string? legalStatus, long? projectId, string? q, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.ParcelView);
        var list = (await QueryAsync<ParcelDto>(Select + "\n" + """
             WHERE p.IsDeleted = 0 AND (@status IS NULL OR p.LegalStatus = @status) AND (@projectId IS NULL OR p.ProjectId = @projectId)
               AND (@search IS NULL OR p.ParcelCode LIKE @search OR p.ParcelName LIKE @search OR p.CertificateNo LIKE @search OR p.Address LIKE @search)
             ORDER BY p.ParcelCode;
             """, new { status = string.IsNullOrWhiteSpace(legalStatus) ? null : legalStatus.Trim().ToUpperInvariant(), projectId, search = Like(q) })).ToList();
        return await WithAddressAsync(list, ct);
    }

    private const string Select = """
        SELECT p.Id, p.LegalEntityId, p.ParcelCode, p.ParcelName, p.ProjectId, p.Province, p.District, p.Ward, p.ProvinceCode, p.CommuneCode, p.Address, p.MapSheetNo, p.ParcelNo, p.AreaM2,
               p.LandUsePurpose, p.UseTerm, p.CertificateNo, p.CertificateDocumentId, p.LegalStatus, p.VerifiedBy, p.VerifiedAt, p.Note, p.StatusReason,
               p.CreatedBy, p.CreatedAt, CONVERT(varchar(20), CAST(p.RowVersion AS bigint)) AS RowVersion
        FROM land.Parcel p
        """;

    private async Task<IReadOnlyList<ParcelDto>> WithAddressAsync(IReadOnlyList<ParcelDto> items, CancellationToken ct)
    {
        var checks = await adminUnits.CheckAsync(items.Select(p => (p.ProvinceCode, p.CommuneCode)).ToList(), ct: ct);
        return items.Select((p, i) => p with { AddressCodeStatus = checks[i].Status, AddressCodeProblem = checks[i].Problem }).ToList();
    }

    private sealed record Valid(string Name, string Province, string? District, string? Ward, string? ProvinceCode, string? CommuneCode, string? Address, string? MapSheetNo, string? ParcelNo, decimal Area,
        string Purpose, string? UseTerm, string? CertificateNo, string? Note);

    private async Task<Valid> ValidateAsync(long le, ParcelInput r, CancellationToken ct)
    {
        var area = Math.Round(Input.Required(r.AreaM2, "areaM2"), 2);
        if (area <= 0) throw ValidationException.For("areaM2", "Diện tích phải > 0.");
        if (r.ProjectId is { } pid && (await projects.GetProjectAsync(pid, ct))?.LegalEntityId != le)
            throw new BusinessRuleException("LAND_PROJECT_INVALID", "Dự án không thuộc pháp nhân của thửa đất.");
        if (r.CertificateDocumentId is { } did && (await documents.GetAsync(did, ct))?.LegalEntityId != le)
            throw new BusinessRuleException("LAND_DOCUMENT_INVALID", "Giấy chứng nhận phải là tài liệu của pháp nhân.");
        // ADR-093: optional codes of the administrative unit list in force (commune inside province); the free-text names stay for documents
        // that still name the old district level. Without a typed name, the official name of the chosen unit is stored.
        var (province, commune) = await adminUnits.RequireAsync(Input.Optional(r.ProvinceCode, "provinceCode", 10), Input.Optional(r.CommuneCode, "communeCode", 10),
            provinceRequired: false, "provinceCode", "communeCode", ct: ct);
        var provinceName = Input.Optional(r.Province, "province", 200) ?? province?.FullName ?? Input.Text(r.Province, "province", 200);
        return new Valid(Input.Text(r.ParcelName, "parcelName", 200), provinceName, Input.Optional(r.District, "district", 200),
            Input.Optional(r.Ward, "ward", 200) ?? commune?.FullName, province?.Code, commune?.Code, Input.Optional(r.Address, "address", 500), Input.Optional(r.MapSheetNo, "mapSheetNo", 50),
            Input.Optional(r.ParcelNo, "parcelNo", 50), area, Input.Code(r.LandUsePurpose, "landUsePurpose"), Input.Optional(r.UseTerm, "useTerm", 100),
            Input.Optional(r.CertificateNo, "certificateNo", 100), Input.Optional(r.Note, "note", 2000));
    }

    internal static long RowVersion(string? value) =>
        long.TryParse(value, out var v) ? v : string.IsNullOrWhiteSpace(value) ? throw new RowVersionRequiredException()
            : throw ValidationException.For("rowVersion", "rowVersion không hợp lệ.");
}
