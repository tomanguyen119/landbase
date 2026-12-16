using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Authorization;

public sealed record SigningAuthorityRequest(long? LegalEntityId, long? UserId, string? DocumentScope, decimal? MaxAmount, long? ProjectId,
    string? AuthorizationDocNo, long? DocumentId, DateOnly? ValidFrom, DateOnly? ValidTo);
public sealed record SigningAuthorityAction(string? Reason);
public sealed record SigningAuthorityDto(long Id, long LegalEntityId, long UserId, string? UserName, string DocumentScope, decimal? MaxAmount, long? ProjectId,
    string? AuthorizationDocNo, long? DocumentId, DateOnly ValidFrom, DateOnly? ValidTo, string Status, long? CreatedBy, DateTime CreatedAt,
    long? ApprovedBy, DateTime? ApprovedAt, DateTime? RevokedAt, string? RevokeReason);

/// <summary>
/// Signing authorities (05 §7.1 core.signingauthority.manage, 06 §3.2): a legal delegation, so it takes two people – one records it with the
/// authorization document (number + scanned file), another approves it (step-up); neither may be the person authorized. Revoking needs a reason.
/// Only ACTIVE authorities count (<see cref="CheckAsync"/>). Every change is audited.
/// </summary>
public sealed class SigningAuthorityService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit, IDocumentDirectory documents,
    IUserDirectory users) : RepositoryBase(db), ISigningAuthorities
{
    public const string Entity = "core.SigningAuthority";
    public static readonly string[] Scopes = [SigningScopes.SaleContract, SigningScopes.DepositAgreement, "PURCHASE_CONTRACT", SigningScopes.HandoverMinutes,
        SigningScopes.All];

    public async Task<SigningAuthorityDto> CreateAsync(SigningAuthorityRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.SigningAuthorityManage);
        var le = r.LegalEntityId ?? throw ValidationException.For("legalEntityId", "Bắt buộc.");
        if (!me.LegalEntityIds.Contains(le)) throw ValidationException.For("legalEntityId", "Pháp nhân không thuộc ngữ cảnh làm việc.");
        var userId = r.UserId ?? throw ValidationException.For("userId", "Bắt buộc.");
        if (userId == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Không tự lập thẩm quyền ký cho chính mình.");
        if ((await users.GetUsersAsync([userId], ct)) is not [{ IsActive: true, UserType: "INTERNAL" }])
            throw ValidationException.For("userId", "Không tìm thấy người dùng nội bộ đang hoạt động.");
        var scope = (r.DocumentScope ?? "").Trim().ToUpperInvariant();
        if (!Scopes.Contains(scope)) throw ValidationException.For("documentScope", $"Một trong: {string.Join(", ", Scopes)}.");
        if (r.MaxAmount is <= 0) throw ValidationException.For("maxAmount", "Hạn mức phải lớn hơn 0 (bỏ trống = không giới hạn).");
        var docNo = (r.AuthorizationDocNo ?? "").Trim();
        if (docNo.Length is 0 or > 100) throw ValidationException.For("authorizationDocNo", "Bắt buộc số giấy ủy quyền / quyết định (≤ 100 ký tự).");
        var docId = r.DocumentId ?? throw ValidationException.For("documentId", "Bắt buộc bản scan giấy ủy quyền.");
        if (await documents.GetAsync(docId, ct) is not { } doc || doc.LegalEntityId != le)
            throw ValidationException.For("documentId", "Không tìm thấy tài liệu trong pháp nhân.");
        var from = r.ValidFrom ?? throw ValidationException.For("validFrom", "Bắt buộc.");
        if (r.ValidTo is { } to && to < from) throw ValidationException.For("validTo", "Không trước ngày hiệu lực.");
        var id = await Db.InTransactionAsync(async () =>
        {
            var newId = await ScalarAsync<long>("""
                INSERT INTO core.SigningAuthority (TenantId, LegalEntityId, UserId, DocumentScope, MaxAmount, ProjectId, AuthorizationDocNo, DocumentId, ValidFrom,
                    ValidTo, Status, CreatedBy)
                OUTPUT INSERTED.Id
                VALUES (@TenantId, @le, @grantee, @scope, @MaxAmount, @ProjectId, @docNo, @docId, @from, @ValidTo, 'PENDING_APPROVAL', @UserId);
                """, new { me.TenantId, le, grantee = userId, scope, r.MaxAmount, r.ProjectId, docNo, docId, from, r.ValidTo, me.UserId });
            await audit.WriteAsync("CREATE", Entity, newId, after: new { userId, scope, r.MaxAmount, r.ProjectId, docNo, docId, from, r.ValidTo },
                legalEntityId: le, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<SigningAuthorityDto> ApproveAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.SigningAuthorityManage);
        await Db.InTransactionAsync(async () =>
        {
            var a = await LockAsync(id);
            if (a.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Thẩm quyền ký không ở trạng thái chờ duyệt.");
            if (a.CreatedBy == me.UserId || a.UserId == me.UserId)
                throw new BusinessRuleException("SOD_VIOLATION", "Người lập / người được ủy quyền không tự duyệt thẩm quyền ký.");
            await ExecAsync("""
                UPDATE core.SigningAuthority SET Status = 'ACTIVE', ApprovedBy = @UserId, ApprovedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                    UpdatedBy = @UserId
                WHERE Id = @id AND Status = 'PENDING_APPROVAL';
                """, new { id, me.UserId });
            await audit.WriteAsync("APPROVE", Entity, id, before: new { a.Status }, after: new { Status = "ACTIVE" }, legalEntityId: a.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<SigningAuthorityDto> RevokeAsync(long id, SigningAuthorityAction r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.SigningAuthorityManage);
        var reason = (r.Reason ?? "").Trim();
        if (reason.Length is < 5 or > 1000) throw ValidationException.For("reason", "Nêu lý do (5–1000 ký tự).");
        await Db.InTransactionAsync(async () =>
        {
            var a = await LockAsync(id);
            if (a.Status == "REVOKED") throw new BusinessRuleException("INVALID_TRANSITION", "Thẩm quyền ký đã bị thu hồi.");
            await ExecAsync("""
                UPDATE core.SigningAuthority SET Status = 'REVOKED', RevokedBy = @UserId, RevokedAt = SYSUTCDATETIME(), RevokeReason = @reason,
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND Status <> 'REVOKED';
                """, new { id, reason, me.UserId });
            await audit.WriteAsync("REVOKE", Entity, id, before: new { a.Status }, after: new { Status = "REVOKED", reason }, legalEntityId: a.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<IReadOnlyList<SigningAuthorityDto>> ListAsync(long? userId, string? status, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.SigningAuthorityView);
        var rows = (await QueryAsync<SigningAuthorityDto>($"""
            {Select} WHERE a.IsDeleted = 0 AND (@userId IS NULL OR a.UserId = @userId) AND (@status IS NULL OR a.Status = @status) ORDER BY a.Id DESC;
            """, new { userId, status })).ToList();
        return await NamedAsync(rows, ct);
    }

    public async Task<SigningAuthorityDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.SigningAuthorityView);
        var row = await FirstAsync<SigningAuthorityDto>($"{Select} WHERE a.Id = @id AND a.IsDeleted = 0;", new { id })
                  ?? throw new NotFoundException("Thẩm quyền ký", id);
        return (await NamedAsync([row], ct))[0];
    }

    public async Task<SigningAuthorityCheck> CheckAsync(long userId, long legalEntityId, string scope, decimal amount, long? projectId, DateOnly date,
        CancellationToken ct = default)
    {
        var rows = (await QueryAsync<(long Id, string DocumentScope, decimal? MaxAmount, long? ProjectId, string? AuthorizationDocNo, DateOnly ValidFrom,
            DateOnly? ValidTo)>("""
            SELECT Id, DocumentScope, MaxAmount, ProjectId, AuthorizationDocNo, ValidFrom, ValidTo FROM core.SigningAuthority
            WHERE UserId = @userId AND LegalEntityId = @legalEntityId AND Status = 'ACTIVE' AND IsDeleted = 0 AND DocumentScope IN (@scope, 'ALL');
            """, new { userId, legalEntityId, scope })).ToList();
        if (rows.Count == 0) return new SigningAuthorityCheck(false, null, null, "Người ký chưa có thẩm quyền ký hiệu lực cho loại chứng từ này.");
        var valid = rows.Where(r => r.ValidFrom <= date && (r.ValidTo is null || r.ValidTo >= date)).ToList();
        if (valid.Count == 0) return new SigningAuthorityCheck(false, null, null, $"Thẩm quyền ký không hiệu lực vào ngày {date:dd/MM/yyyy}.");
        var inProject = valid.Where(r => r.ProjectId is null || r.ProjectId == projectId).ToList();
        if (inProject.Count == 0) return new SigningAuthorityCheck(false, null, null, "Thẩm quyền ký không bao gồm dự án này.");
        var ok = inProject.Where(r => r.MaxAmount is null || r.MaxAmount >= amount).OrderBy(r => r.MaxAmount ?? decimal.MaxValue).FirstOrDefault();
        return ok == default
            ? new SigningAuthorityCheck(false, null, null, "Giá trị hợp đồng vượt hạn mức thẩm quyền ký.")
            : new SigningAuthorityCheck(true, ok.Id, ok.AuthorizationDocNo, $"Thẩm quyền ký theo {ok.AuthorizationDocNo}.");
    }

    private async Task<List<SigningAuthorityDto>> NamedAsync(List<SigningAuthorityDto> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return rows;
        var names = (await users.GetUsersAsync(rows.Select(r => r.UserId).Distinct().ToList(), ct)).ToDictionary(u => u.Id, u => u.FullName);
        return rows.Select(r => r with { UserName = names.GetValueOrDefault(r.UserId) }).ToList();
    }

    private async Task<(long Id, long LegalEntityId, long UserId, string Status, long? CreatedBy)> LockAsync(long id)
    {
        var a = await FirstAsync<(long Id, long LegalEntityId, long UserId, string Status, long? CreatedBy)>(
            "SELECT Id, LegalEntityId, UserId, Status, CreatedBy FROM core.SigningAuthority WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;", new { id });
        return a == default ? throw new NotFoundException("Thẩm quyền ký", id) : a;
    }

    private const string Select = """
        SELECT a.Id, a.LegalEntityId, a.UserId, CAST(NULL AS nvarchar(200)) AS UserName, a.DocumentScope, a.MaxAmount, a.ProjectId, a.AuthorizationDocNo,
               a.DocumentId, a.ValidFrom, a.ValidTo, a.Status, a.CreatedBy, a.CreatedAt, a.ApprovedBy, a.ApprovedAt, a.RevokedAt, a.RevokeReason
        FROM core.SigningAuthority a
        """;
}
