using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Identity;

public sealed record CreateUserRequest(string UserName, string Email, string FullName, string? Phone, string InitialPassword,
    IReadOnlyList<long> LegalEntityIds, long? DefaultLegalEntityId);
/// <summary>An external portal account (ADR-043/046): CUSTOMER with the customer, AGENCY with the agency partner, VENDOR with the supplier. The caller (host) has
/// checked that the customer / partner is known to every legal entity listed.</summary>
public sealed record CreatePortalUserRequest(string? UserType, long? CustomerId, long? PartnerId, string UserName, string Email, string FullName,
    string? Phone, string InitialPassword, IReadOnlyList<long> LegalEntityIds);
/// <summary>ADR-096 (BQ-181): periodic review of external portal accounts – who, for whom, created by whom, last sign-in.</summary>
public sealed record PortalAccountReviewItem(long Id, string UserName, string FullName, string UserType, long? PartnerId, long? CustomerId, string Status,
    bool IsLocked, DateTime CreatedAt, long? CreatedBy, string? CreatedByName, DateTime? LastLoginAt, int? DaysSinceLastLogin);
/// <summary>The legal entities a user works in (core.UserLegalEntity) and the default one.</summary>
public sealed record UserLegalEntitiesRequest(IReadOnlyList<long>? LegalEntityIds, long? DefaultLegalEntityId);
public sealed record UserLegalEntityDto(long LegalEntityId, string LegalEntityCode, string LegalName, bool IsDefault);
public sealed record UserDto(long Id, string UserName, string Email, string FullName, string UserType, bool IsTenantAdmin, bool IsLocked, string Status,
    bool MustChangePassword, DateTime? LastLoginAt, bool MfaEnabled = false);

/// <summary>
/// Internal users of the tenant (06 §3.2). core.AppUser is outside row-level security (identity table), so every statement here filters
/// on the caller's tenant explicitly. A new user must change the initial password at first login.
/// </summary>
public sealed class UserAdministration(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit, PasswordService passwords)
    : RepositoryBase(db)
{
    public async Task<IReadOnlyList<UserDto>> ListAsync()
    {
        permissions.Ensure(PlatformPermissions.UserView);
        return (await QueryAsync<UserDto>("""
            SELECT Id, UserName, Email, FullName, UserType, IsTenantAdmin, IsLocked, Status, MustChangePassword, LastLoginAt, MfaEnabled
            FROM core.AppUser WHERE TenantId = @TenantId AND IsDeleted = 0 AND UserType <> 'SYSTEM' ORDER BY UserName;
            """, new { me.TenantId })).ToList();
    }

    public Task<long> CreateAsync(CreateUserRequest req, CancellationToken ct = default) => CreateCoreAsync(req, "INTERNAL", null, null, ct);

    /// <summary>
    /// ADR-096 (BQ-181): every external portal account (customer, agency, vendor) with its creator and last sign-in, for the periodic access review
    /// (core.user.view). Accounts never used or idle the longest come first. Reading it changes nothing; locking stays a separate, audited action.
    /// </summary>
    public async Task<IReadOnlyList<PortalAccountReviewItem>> PortalAccountReviewAsync(string? userType, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.UserView);
        var type = string.IsNullOrWhiteSpace(userType) ? null : userType.Trim().ToUpperInvariant();
        if (type is not (null or "CUSTOMER" or "AGENCY" or "VENDOR")) throw ValidationException.For("userType", "CUSTOMER, AGENCY hoặc VENDOR.");
        return (await QueryAsync<PortalAccountReviewItem>("""
            SELECT u.Id, u.UserName, u.FullName, u.UserType, u.PartnerId, u.CustomerId, u.Status, u.IsLocked, u.CreatedAt, u.CreatedBy,
                   c.FullName AS CreatedByName, u.LastLoginAt,
                   CASE WHEN u.LastLoginAt IS NULL THEN NULL ELSE DATEDIFF(DAY, u.LastLoginAt, SYSUTCDATETIME()) END AS DaysSinceLastLogin
            FROM core.AppUser u
            LEFT JOIN core.AppUser c ON c.Id = u.CreatedBy AND c.TenantId = u.TenantId
            WHERE u.TenantId = @TenantId AND u.IsDeleted = 0 AND u.UserType IN ('CUSTOMER', 'AGENCY', 'VENDOR') AND (@type IS NULL OR u.UserType = @type)
            ORDER BY CASE WHEN u.LastLoginAt IS NULL THEN 0 ELSE 1 END, u.LastLoginAt, u.Id;
            """, new { me.TenantId, type })).ToList();
    }

    public Task<long> CreatePortalUserAsync(CreatePortalUserRequest req, CancellationToken ct = default)
    {
        var type = req.UserType?.Trim().ToUpperInvariant();
        if (type == "CUSTOMER" && (req.CustomerId is null || req.PartnerId is not null))
            throw ValidationException.For("customerId", "Tài khoản khách hàng phải gắn đúng một khách hàng.");
        if (type == "AGENCY" && (req.PartnerId is null || req.CustomerId is not null))
            throw ValidationException.For("partnerId", "Tài khoản đại lý phải gắn đúng một đối tác.");
        if (type == "VENDOR" && (req.PartnerId is null || req.CustomerId is not null))
            throw ValidationException.For("partnerId", "Tài khoản nhà cung cấp phải gắn đúng một nhà cung cấp.");
        if (type is not ("CUSTOMER" or "AGENCY" or "VENDOR")) throw ValidationException.For("userType", "Chỉ tạo được tài khoản CUSTOMER, AGENCY hoặc VENDOR.");
        if (req.LegalEntityIds.Count == 0) throw ValidationException.For("legalEntityIds", "Chọn ít nhất một pháp nhân.");
        return CreateCoreAsync(new CreateUserRequest(req.UserName, req.Email, req.FullName, req.Phone, req.InitialPassword, req.LegalEntityIds,
            req.LegalEntityIds[0]), type, req.CustomerId, req.PartnerId, ct);
    }

    private async Task<long> CreateCoreAsync(CreateUserRequest req, string userType, long? customerId, long? partnerId, CancellationToken ct)
    {
        permissions.Ensure(PlatformPermissions.UserManage);
        if (string.IsNullOrWhiteSpace(req.UserName) || req.UserName.Length > 100 || !req.UserName.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-'))
            throw ValidationException.For("userName", "Tên đăng nhập 1–100 ký tự: chữ, số, '.', '_', '-'.");
        if (string.IsNullOrWhiteSpace(req.Email) || !req.Email.Contains('@') || req.Email.Length > 255) throw ValidationException.For("email", "Email không hợp lệ.");
        if (string.IsNullOrWhiteSpace(req.FullName)) throw ValidationException.For("fullName", "Bắt buộc nhập.");
        if (req.DefaultLegalEntityId is { } d && !req.LegalEntityIds.Contains(d))
            throw ValidationException.For("defaultLegalEntityId", "Pháp nhân mặc định phải nằm trong danh sách pháp nhân.");
        passwords.EnsurePolicy(req.InitialPassword, req.UserName);
        var les = req.LegalEntityIds.Distinct().ToList();

        return await Db.InTransactionAsync(async () =>
        {
            var normalizedEmail = req.Email.Trim().ToUpperInvariant();
            if (await ScalarAsync<int>("""
                    SELECT COUNT(*) FROM core.AppUser WITH (UPDLOCK, HOLDLOCK)
                    WHERE TenantId = @TenantId AND IsDeleted = 0 AND (UserName = @UserName OR NormalizedEmail = @normalizedEmail);
                    """, new { me.TenantId, req.UserName, normalizedEmail }) > 0)
                throw new ConflictException("Tên đăng nhập hoặc email đã được dùng.", "CORE_USER_DUPLICATE");
            if (les.Count > 0 && await ScalarAsync<int>("SELECT COUNT(*) FROM core.LegalEntity WHERE Id IN @les AND IsDeleted = 0", new { les }) != les.Count)
                throw ValidationException.For("legalEntityIds", "Có pháp nhân không tồn tại.");

            var id = await ScalarAsync<long>("""
                INSERT core.AppUser (TenantId, UserName, Email, NormalizedEmail, PasswordHash, FullName, Phone, UserType, CustomerId, PartnerId,
                                          MustChangePassword, CreatedBy)
                OUTPUT inserted.Id VALUES (@TenantId, @UserName, @Email, @normalizedEmail, @Hash, @FullName, @Phone, @userType, @customerId, @partnerId, 1, @UserId);
                """, new { me.TenantId, req.UserName, Email = req.Email.Trim(), normalizedEmail, Hash = passwords.Hash(req.InitialPassword), req.FullName,
                           req.Phone, userType, customerId, partnerId, me.UserId });
            foreach (var le in les)
                await ExecAsync("""
                    INSERT core.UserLegalEntity (TenantId, UserId, LegalEntityId, IsDefault, CreatedBy) VALUES (@TenantId, @NewUserId, @Le, @IsDefault, @UserId);
                    """, new { me.TenantId, NewUserId = id, Le = le, IsDefault = le == req.DefaultLegalEntityId, me.UserId });
            await audit.WriteAsync("CREATE", "core.AppUser", id, null, new { req.UserName, req.Email, req.FullName, userType, customerId, partnerId, LegalEntityIds = les,
                req.DefaultLegalEntityId }, null, ct);
            return id;
        }, ct: ct);
    }

    /// <summary>Locks or unlocks a user. Locking rotates the security stamp: every session and access token of that user stops at once.</summary>
    public async Task SetLockedAsync(long userId, bool locked, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.UserManage);
        if (userId == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Không được tự khóa/mở khóa tài khoản của chính mình.");
        await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE core.AppUser SET IsLocked = @locked, SecurityStamp = CASE WHEN @locked = 1 THEN NEWID() ELSE SecurityStamp END,
                       FailedLoginCount = 0, LockoutEndAt = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @TargetUserId AND TenantId = @TenantId AND IsDeleted = 0 AND UserType <> 'SYSTEM';
                UPDATE core.UserSession SET Status = 'REVOKED', RevokedAt = SYSUTCDATETIME(), RevokeReason = 'USER_LOCKED'
                WHERE @locked = 1 AND UserId = @TargetUserId AND TenantId = @TenantId AND Status = 'ACTIVE';
                """, new { TargetUserId = userId, locked, me.UserId, me.TenantId });
            if (n == 0) throw new NotFoundException("Người dùng", userId);
            await audit.WriteAsync(locked ? "LOCK" : "UNLOCK", "core.AppUser", userId, null, null, null, ct);
        }, ct: ct);
    }

    /// <summary>
    /// Sets a temporary password for another user who forgot theirs: they must change it at the next sign-in; every current session ends and
    /// a lockout is cleared. Never on oneself (use change password). The administrator hands the temporary password over out of band.
    /// </summary>
    public async Task ResetPasswordAsync(long userId, string temporaryPassword, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.UserManage);
        if (userId == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Dùng chức năng đổi mật khẩu cho tài khoản của chính mình.");
        var userName = await ScalarAsync<string?>("""
            SELECT UserName FROM core.AppUser WHERE Id = @userId AND TenantId = @TenantId AND IsDeleted = 0 AND UserType <> 'SYSTEM';
            """, new { userId, me.TenantId }) ?? throw new NotFoundException("Người dùng", userId);
        passwords.EnsurePolicy(temporaryPassword, userName);
        await Db.InTransactionAsync(async () =>
        {
            await ExecAsync("""
                UPDATE core.AppUser SET PasswordHash = @Hash, MustChangePassword = 1, PasswordChangedAt = SYSUTCDATETIME(), SecurityStamp = NEWID(),
                       FailedLoginCount = 0, LockoutEndAt = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @TargetUserId AND TenantId = @TenantId;
                UPDATE core.UserSession SET Status = 'REVOKED', RevokedAt = SYSUTCDATETIME(), RevokeReason = 'PASSWORD_RESET'
                WHERE UserId = @TargetUserId AND TenantId = @TenantId AND Status = 'ACTIVE';
                """, new { Hash = passwords.Hash(temporaryPassword), TargetUserId = userId, me.UserId, me.TenantId });
            await audit.WriteAsync("PASSWORD_RESET", "core.AppUser", userId, null, null, null, ct);
        }, ct: ct);
    }

    public async Task<IReadOnlyList<UserLegalEntityDto>> ListLegalEntitiesAsync(long userId, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.UserView);
        if (await ScalarAsync<int>("SELECT COUNT(*) FROM core.AppUser WHERE Id = @TargetUserId AND TenantId = @TenantId AND IsDeleted = 0;",
                new { TargetUserId = userId, me.TenantId }) == 0)
            throw new NotFoundException("Người dùng", userId);
        return (await QueryAsync<UserLegalEntityDto>("""
            SELECT ule.LegalEntityId, le.LegalEntityCode, le.LegalName, ule.IsDefault
            FROM core.UserLegalEntity ule JOIN core.LegalEntity le ON le.Id = ule.LegalEntityId
            WHERE ule.UserId = @TargetUserId AND ule.TenantId = @TenantId AND le.IsDeleted = 0
            ORDER BY le.LegalEntityCode;
            """, new { TargetUserId = userId, me.TenantId })).ToList();
    }

    /// <summary>
    /// Replaces the legal entities an internal user works in (05 §1 L3) and the default one. A membership grants no permission by itself: what the
    /// user may do there still comes from role assignments (critical ones approved by a second person). Never on oneself (SoD), audited before /
    /// after; the request context reads memberships on every request, so the change applies at once (removed ones refuse X-Legal-Entity-Id).
    /// </summary>
    public async Task<IReadOnlyList<UserLegalEntityDto>> SetLegalEntitiesAsync(long userId, UserLegalEntitiesRequest req, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.UserManage);
        if (userId == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Không được tự thay đổi pháp nhân làm việc của chính mình.");
        var les = (req.LegalEntityIds ?? []).Distinct().ToList();
        if (les.Count == 0) throw ValidationException.For("legalEntityIds", "Chọn ít nhất một pháp nhân.");
        var def = req.DefaultLegalEntityId ?? les[0];
        if (!les.Contains(def)) throw ValidationException.For("defaultLegalEntityId", "Pháp nhân mặc định phải nằm trong danh sách pháp nhân.");
        await Db.InTransactionAsync(async () =>
        {
            var userType = await ScalarAsync<string?>("""
                SELECT UserType FROM core.AppUser WITH (UPDLOCK) WHERE Id = @TargetUserId AND TenantId = @TenantId AND IsDeleted = 0;
                """, new { TargetUserId = userId, me.TenantId }) ?? throw new NotFoundException("Người dùng", userId);
            if (userType != "INTERNAL")
                throw ValidationException.For("userId", "Chỉ đổi pháp nhân cho người dùng nội bộ (tài khoản cổng thông tin / khoá API gắn pháp nhân khi tạo).");
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM core.LegalEntity WHERE Id IN @les AND IsDeleted = 0 AND Status = 'ACTIVE'", new { les }) != les.Count)
                throw ValidationException.For("legalEntityIds", "Có pháp nhân không tồn tại hoặc không hoạt động.");
            var before = (await QueryAsync<(long LegalEntityId, bool IsDefault)>(
                "SELECT LegalEntityId, IsDefault FROM core.UserLegalEntity WHERE UserId = @TargetUserId AND TenantId = @TenantId;", new { TargetUserId = userId, me.TenantId })).ToList();
            await ExecAsync("DELETE FROM core.UserLegalEntity WHERE UserId = @TargetUserId AND TenantId = @TenantId AND LegalEntityId NOT IN @les;",
                new { TargetUserId = userId, me.TenantId, les });
            foreach (var le in les.Where(x => before.All(b => b.LegalEntityId != x)))
                await ExecAsync("""
                    INSERT core.UserLegalEntity (TenantId, UserId, LegalEntityId, IsDefault, CreatedBy) VALUES (@TenantId, @TargetUserId, @le, 0, @UserId);
                    """, new { me.TenantId, TargetUserId = userId, le, me.UserId });
            await ExecAsync("UPDATE core.UserLegalEntity SET IsDefault = CASE WHEN LegalEntityId = @def THEN 1 ELSE 0 END WHERE UserId = @TargetUserId AND TenantId = @TenantId;",
                new { def, TargetUserId = userId, me.TenantId });
            await audit.WriteAsync("SET_LEGAL_ENTITIES", "core.AppUser", userId,
                new { LegalEntityIds = before.Select(b => b.LegalEntityId).Order().ToList(), Default = before.Where(b => b.IsDefault).Select(b => (long?)b.LegalEntityId).FirstOrDefault() },
                new { LegalEntityIds = les.Order().ToList(), Default = def }, null, ct);
        }, ct: ct);
        return await ListLegalEntitiesAsync(userId, ct);
    }

    /// <summary>
    /// Clears another user's two-step sign-in (lost or replaced phone): the user signs in with the password only and should register a new
    /// authenticator. Rotates the security stamp so every current session of that user ends. Never on oneself (SoD).
    /// </summary>
    public async Task ResetMfaAsync(long userId, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.UserManage);
        if (userId == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Không được tự đặt lại xác thực hai bước của chính mình.");
        await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE core.AppUser SET MfaEnabled = 0, MfaSecretEnc = NULL, MfaEnabledAt = NULL, MfaLastStep = NULL, MfaRecoveryJson = NULL, SecurityStamp = NEWID(),
                       UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @TargetUserId AND TenantId = @TenantId AND IsDeleted = 0 AND UserType <> 'SYSTEM';
                UPDATE core.UserSession SET Status = 'REVOKED', RevokedAt = SYSUTCDATETIME(), RevokeReason = 'MFA_RESET'
                WHERE UserId = @TargetUserId AND TenantId = @TenantId AND Status = 'ACTIVE';
                """, new { TargetUserId = userId, me.UserId, me.TenantId });
            if (n == 0) throw new NotFoundException("Người dùng", userId);
            await audit.WriteAsync("MFA_RESET", "core.AppUser", userId, null, null, null, ct);
        }, ct: ct);
    }
}

/// <summary>
/// Creates the first tenant and its administrator (run once by LandBase.Migrator --bootstrap with values from the environment / secret store).
/// The administrator only has platform administration rights (05 §1 principle 4) and must change the password at first login.
/// No business data (legal entities, roles, rules) is created: those are real decisions of the customer.
/// </summary>
public sealed class TenantBootstrapper(DbSessionFactory sessions, PasswordService passwords)
{
    public sealed record Request(string TenantCode, string TenantName, string AdminUserName, string AdminEmail, string AdminFullName, string AdminPassword);

    /// <returns>false when the tenant already exists (nothing changed).</returns>
    public async Task<bool> RunAsync(Request r, string connectionString, CancellationToken ct = default)
    {
        passwords.EnsurePolicy(r.AdminPassword, r.AdminUserName);
        await using (var check = sessions.Open(new DataContext(), connectionString))
        {
            if (await check.Connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.Tenant WHERE TenantCode = @TenantCode", new { r.TenantCode }) > 0)
                return false;
        }
        long tenantId, userId;
        await using (var db = sessions.Open(new DataContext(), connectionString))
        {
            (tenantId, userId) = await db.InTransactionAsync(async () =>
            {
                var t = await db.Connection.ExecuteScalarAsync<long>(
                    "INSERT core.Tenant (TenantCode, TenantName) OUTPUT inserted.Id VALUES (@TenantCode, @TenantName)", r, db.Transaction);
                var u = await db.Connection.ExecuteScalarAsync<long>("""
                    INSERT core.AppUser (TenantId, UserName, Email, NormalizedEmail, PasswordHash, FullName, UserType, IsTenantAdmin, MustChangePassword)
                    OUTPUT inserted.Id VALUES (@t, @AdminUserName, @AdminEmail, UPPER(@AdminEmail), @Hash, @AdminFullName, 'INTERNAL', 1, 1);
                    """, new { t, r.AdminUserName, r.AdminEmail, Hash = passwords.Hash(r.AdminPassword), r.AdminFullName }, db.Transaction);
                return (t, u);
            }, ct: ct);
        }
        await using (var db = sessions.Open(new DataContext { TenantId = tenantId, UserId = userId, CorrelationId = "bootstrap" }, connectionString))
            await new AuditWriter(db, new Fixed(db.Context)).WriteAsync("BOOTSTRAP", "core.Tenant", tenantId, null, new { r.TenantCode, r.AdminUserName }, ct: ct);
        return true;
    }

    /// <summary>
    /// Adds another tenant administrator (operator path, run with the schema-owner account – never reachable from the API, because granting
    /// administration cannot be approved by the only administrator). A tenant needs two administrators so that critical role assignments can be
    /// approved by a second person (05 §9 #15). Returns false when the user name or e-mail already exists in the tenant (nothing changed).
    /// </summary>
    public async Task<bool> AddAdministratorAsync(string tenantCode, string userName, string email, string fullName, string password,
        string connectionString, CancellationToken ct = default)
    {
        passwords.EnsurePolicy(password, userName);
        long tenantId;
        long? userId;
        await using (var db = sessions.Open(new DataContext(), connectionString))
        {
            tenantId = await db.Connection.ExecuteScalarAsync<long?>("SELECT Id FROM core.Tenant WHERE TenantCode = @tenantCode", new { tenantCode })
                       ?? throw new InvalidOperationException($"Tenant {tenantCode} does not exist.");
            userId = await db.InTransactionAsync(async () =>
            {
                if (await db.Connection.ExecuteScalarAsync<int>("""
                        SELECT COUNT(*) FROM core.AppUser WITH (UPDLOCK, HOLDLOCK)
                        WHERE TenantId = @tenantId AND (UserName = @userName OR NormalizedEmail = UPPER(@email)) AND IsDeleted = 0;
                        """, new { tenantId, userName, email }, db.Transaction) > 0)
                    return (long?)null;
                return await db.Connection.ExecuteScalarAsync<long>("""
                    INSERT core.AppUser (TenantId, UserName, Email, NormalizedEmail, PasswordHash, FullName, UserType, IsTenantAdmin, MustChangePassword)
                    OUTPUT inserted.Id VALUES (@tenantId, @userName, @email, UPPER(@email), @Hash, @fullName, 'INTERNAL', 1, 1);
                    """, new { tenantId, userName, email, Hash = passwords.Hash(password), fullName }, db.Transaction);
            }, ct: ct);
        }
        if (userId is null) return false;
        await using (var audit = sessions.Open(new DataContext { TenantId = tenantId, CorrelationId = "add-admin" }, connectionString))
            await new AuditWriter(audit, new Fixed(audit.Context)).WriteAsync("ADD_TENANT_ADMIN", "core.AppUser", userId, null,
                new { userName, email, Via = "LandBase.Migrator --add-admin" }, ct: ct);
        return true;
    }

    private sealed class Fixed(DataContext c) : IDataContextAccessor
    {
        public DataContext Current => c;
    }
}
