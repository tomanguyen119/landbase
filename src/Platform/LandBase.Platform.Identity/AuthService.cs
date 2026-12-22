using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.Logging;

namespace LandBase.Platform.Identity;

public sealed record LoginRequest(string TenantCode, string UserName, string Password, string? IpAddress = null, string? UserAgent = null, string? OtpCode = null);

/// <summary>A new authenticator secret, shown once: the user scans the URI (or types the secret) and confirms with a code.</summary>
public sealed record MfaSetup(string Secret, string OtpAuthUri);

public sealed record IssuedTokens(string AccessToken, DateTime AccessTokenExpiresAt, string? RefreshToken, DateTime RefreshTokenExpiresAt,
    long TenantId, long UserId, long SessionId, bool MustChangePassword);

/// <summary>The validated identity behind an access token (read from the database on every request).</summary>
public sealed record SessionPrincipal(long TenantId, long UserId, long SessionId, string UserType, bool IsTenantAdmin, bool MustChangePassword,
    DateTime? StepUpUntil, long? CustomerId = null, long? PartnerId = null, bool MfaEnrollmentRequired = false);

/// <summary>
/// Login, refresh-token rotation with reuse detection, logout, step-up and password change (05 §1 L1, 06 §3.1).
/// The identity tables (AppUser, UserSession) are exempt from RLS because they are read before the tenant is known; this class is the
/// only code that reads them, and every write that belongs to a tenant (audit) runs under that tenant's data context.
/// </summary>
public sealed partial class AuthService(DbSessionFactory sessions, AuthOptions options, PasswordService passwords, TokenService tokens, IClock clock,
    ILogger<AuthService> logger, IPiiProtector protector, IEmailQueue email)
{
    private const string InvalidCredentials = "Tên đăng nhập hoặc mật khẩu không đúng.";

    private sealed record UserRow(long Id, long TenantId, string UserName, string? PasswordHash, string UserType, bool IsTenantAdmin, bool IsLocked,
        int FailedLoginCount, DateTime? LockoutEndAt, bool MustChangePassword, Guid SecurityStamp, string Status, bool IsDeleted, long? CustomerId, long? PartnerId,
        bool MfaEnabled, byte[]? MfaSecretEnc, long? MfaLastStep, string Email, string? MfaRecoveryJson);

    private sealed record SessionRow(long Id, long UserId, byte[] RefreshTokenHash, byte[]? PreviousTokenHash, DateTime RefreshExpiresAt, string Status,
        Guid SecurityStamp, DateTime? StepUpUntil);

    private const string UserColumns = """
        u.Id, u.TenantId, u.UserName, u.PasswordHash, u.UserType, u.IsTenantAdmin, u.IsLocked, u.FailedLoginCount, u.LockoutEndAt,
        u.MustChangePassword, u.SecurityStamp, u.Status, u.IsDeleted, u.CustomerId, u.PartnerId, u.MfaEnabled, u.MfaSecretEnc, u.MfaLastStep, u.Email, u.MfaRecoveryJson
        """;

    public async Task<IssuedTokens> LoginAsync(LoginRequest req, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        UserRow? user;
        await using (var lookup = sessions.Open(new DataContext()))
        {
            user = await lookup.Connection.QueryFirstOrDefaultAsync<UserRow>($"""
                SELECT {UserColumns}
                FROM core.Tenant t JOIN core.AppUser u ON u.TenantId = t.Id
                WHERE t.TenantCode = @TenantCode AND t.Status = 'ACTIVE' AND u.UserName = @UserName AND u.IsDeleted = 0;
                """, new { TenantCode = options.EffectiveTenantCode(req.TenantCode), req.UserName });
        }

        if (user is null || user.UserType == "SYSTEM" || user.PasswordHash is null)
        {
            passwords.Verify(null, req.Password); // same cost as a real verification
            throw new AuthenticationFailedException("AUTH_INVALID_CREDENTIALS", InvalidCredentials);
        }
        if (user.LockoutEndAt > now) throw Locked();

        var (ok, rehash) = passwords.Verify(user.PasswordHash, req.Password);
        await using var db = sessions.Open(new DataContext { TenantId = user.TenantId, UserId = user.Id, CorrelationId = "auth" });
        if (!ok)
        {
            await RegisterFailureAsync(db, user, "LOGIN_FAILED", ct);
            throw new AuthenticationFailedException("AUTH_INVALID_CREDENTIALS", InvalidCredentials);
        }
        if (user.IsLocked || user.Status != "ACTIVE") throw Locked();

        long? mfaStep = null;
        (string Old, string New)? recovery = null;
        if (user.MfaEnabled)
        {
            // The password was right; without the second factor nothing is issued. A wrong code counts towards the lockout like a wrong password.
            if (string.IsNullOrWhiteSpace(req.OtpCode))
                throw new AuthenticationFailedException("AUTH_MFA_REQUIRED", "Nhập mã 6 số từ ứng dụng xác thực.");
            if (Totp.NormaliseRecoveryCode(req.OtpCode) is { } rc)
            {
                // A one-time recovery code (ADR-054): removed from the list in the same transaction as the session, so it works once.
                var codes = RecoveryCodes(user.MfaRecoveryJson);
                var hash = Totp.HashRecoveryCode(user.Id, rc);
                if (codes.Remove(hash)) recovery = (user.MfaRecoveryJson!, System.Text.Json.JsonSerializer.Serialize(codes));
            }
            else mfaStep = Totp.Verify(MfaSecret(user), req.OtpCode, now, user.MfaLastStep);
            if (mfaStep is null && recovery is null)
            {
                await RegisterFailureAsync(db, user, "MFA_FAILED", ct);
                throw new AuthenticationFailedException("AUTH_MFA_FAILED", "Mã xác thực không đúng hoặc đã được dùng.");
            }
        }

        var refresh = TokenService.NewRefreshToken();
        var refreshExpires = now.AddDays(options.RefreshTokenDays);
        var sessionId = await db.InTransactionAsync(async () =>
        {
            await db.Connection.ExecuteAsync("""
                UPDATE core.AppUser SET FailedLoginCount = 0, LockoutEndAt = NULL, LastLoginAt = @now,
                       PasswordHash = COALESCE(@NewHash, PasswordHash)
                WHERE Id = @Id;
                """, new { user.Id, now, NewHash = rehash ? passwords.Hash(req.Password) : null }, db.Transaction);
            if (mfaStep is { } step && await db.Connection.ExecuteAsync(
                    "UPDATE core.AppUser SET MfaLastStep = @step WHERE Id = @Id AND (MfaLastStep IS NULL OR MfaLastStep < @step);",
                    new { user.Id, step }, db.Transaction) == 0)
                throw new AuthenticationFailedException("AUTH_MFA_FAILED", "Mã xác thực không đúng hoặc đã được dùng."); // used concurrently
            if (recovery is { } r)
            {
                if (await db.Connection.ExecuteAsync("UPDATE core.AppUser SET MfaRecoveryJson = @New WHERE Id = @Id AND MfaRecoveryJson = @Old;",
                        new { user.Id, r.New, r.Old }, db.Transaction) == 0)
                    throw new AuthenticationFailedException("AUTH_MFA_FAILED", "Mã xác thực không đúng hoặc đã được dùng.");
                await Audit(db, "MFA_RECOVERY_CODE_USED", user.Id, new { remaining = System.Text.Json.JsonSerializer.Deserialize<List<string>>(r.New)!.Count });
            }
            var id = await InsertSessionAsync(db, user, refresh, refreshExpires, req.IpAddress, req.UserAgent);
            await Audit(db, "LOGIN", user.Id, new { sessionId = id, ip = req.IpAddress });
            return id;
        }, ct: ct);

        var (access, accessExpires) = tokens.CreateAccessToken(user.TenantId, user.Id, sessionId, user.SecurityStamp, now);
        return new IssuedTokens(access, accessExpires, refresh, refreshExpires, user.TenantId, user.Id, sessionId, user.MustChangePassword);
    }

    /// <summary>The one place a sign-in session row is created (password sign-in and QR sign-in, ADR-128); call inside the caller's transaction.</summary>
    private static Task<long> InsertSessionAsync(DbSession db, UserRow user, string refresh, DateTime refreshExpires, string? ip, string? userAgent) =>
        db.Connection.ExecuteScalarAsync<long>("""
            INSERT core.UserSession (TenantId, UserId, RefreshTokenHash, RefreshExpiresAt, Status, SecurityStamp, IpAddress, UserAgent, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@TenantId, @UserId, @Hash, @Expires, 'ACTIVE', @Stamp, @Ip, @Ua, @UserId);
            """, new { user.TenantId, UserId = user.Id, Hash = TokenService.HashRefreshToken(refresh), Expires = refreshExpires,
                       Stamp = user.SecurityStamp, Ip = Truncate(ip, 64), Ua = Truncate(userAgent, 300) }, db.Transaction);

    /// <summary>
    /// ADR-128: what the anonymous sign-in screen may know about this address – whether the tenant code must be typed and, when the address
    /// belongs to one tenant (Auth:DefaultTenantCode), that tenant's display name. No other tenant is ever listed.
    /// </summary>
    public async Task<(bool TenantCodeRequired, string? TenantName)> SignInOptionsAsync(CancellationToken ct = default)
    {
        var code = options.DefaultTenantCode.Trim();
        if (code.Length == 0) return (true, null);
        await using var lookup = sessions.Open(new DataContext());
        var name = await lookup.Connection.ExecuteScalarAsync<string?>(
            "SELECT TenantName FROM core.Tenant WHERE TenantCode = @code AND Status = 'ACTIVE';", new { code });
        // A default that names no active tenant (typo, tenant not bootstrapped yet, suspended) must not hide the field: users could
        // then never sign in. The screen asks for the code as before; an explicit code always wins over the default.
        return name is null ? (true, null) : (false, name);
    }

    /// <summary>
    /// Rotates the refresh token. A token that was already rotated away being presented again means it was stolen or replayed:
    /// the whole session is revoked (AUTH_REFRESH_REUSED) and both parties must log in again.
    /// </summary>
    public async Task<IssuedTokens> RefreshAsync(string refreshToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) throw Invalid();
        var now = clock.UtcNow;
        var hash = TokenService.HashRefreshToken(refreshToken);
        SessionRow? s;
        UserRow? u;
        await using (var lookup = sessions.Open(new DataContext()))
        {
            s = await lookup.Connection.QueryFirstOrDefaultAsync<SessionRow>("""
                SELECT Id, UserId, RefreshTokenHash, PreviousTokenHash, RefreshExpiresAt, Status, SecurityStamp, StepUpUntil
                FROM core.UserSession WHERE RefreshTokenHash = @hash OR PreviousTokenHash = @hash;
                """, new { hash });
            if (s is null) throw Invalid();
            u = await lookup.Connection.QueryFirstAsync<UserRow>($"SELECT {UserColumns} FROM core.AppUser u WHERE u.Id = @UserId", new { s.UserId });
        }

        await using var db = sessions.Open(new DataContext { TenantId = u.TenantId, UserId = u.Id, CorrelationId = "auth" });
        if (s.Status != "ACTIVE") throw Invalid();
        if (s.PreviousTokenHash is not null && s.PreviousTokenHash.SequenceEqual(hash))
        {
            await RevokeAsync(db, s.Id, u.Id, "REFRESH_REUSED", ct);
            logger.LogWarning("Refresh token reuse detected for session {SessionId}; session revoked", s.Id);
            throw new AuthenticationFailedException("AUTH_REFRESH_REUSED", "Phiên đăng nhập đã bị thu hồi vì phát hiện dùng lại token. Vui lòng đăng nhập lại.");
        }
        if (s.RefreshExpiresAt <= now || !UsableUser(u, now) || u.SecurityStamp != s.SecurityStamp) throw Invalid();

        var next = TokenService.NewRefreshToken();
        var n = await db.Connection.ExecuteAsync("""
            UPDATE core.UserSession SET PreviousTokenHash = RefreshTokenHash, RefreshTokenHash = @Next, RotatedAt = @now, LastSeenAt = @now
            WHERE Id = @Id AND RefreshTokenHash = @Current AND Status = 'ACTIVE';
            """, new { s.Id, Next = TokenService.HashRefreshToken(next), Current = hash, now });
        if (n == 0) throw Invalid(); // a concurrent refresh won the race
        var (access, accessExpires) = tokens.CreateAccessToken(u.TenantId, u.Id, s.Id, u.SecurityStamp, now);
        return new IssuedTokens(access, accessExpires, next, s.RefreshExpiresAt, u.TenantId, u.Id, s.Id, u.MustChangePassword);
    }

    /// <summary>Revokes the session that owns the refresh token (logout from the cookie).</summary>
    public async Task LogoutAsync(string? refreshToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return;
        var hash = TokenService.HashRefreshToken(refreshToken);
        (long Id, long UserId, long TenantId)? s;
        await using (var lookup = sessions.Open(new DataContext()))
            s = await lookup.Connection.QueryFirstOrDefaultAsync<(long, long, long)?>(
                "SELECT Id, UserId, TenantId FROM core.UserSession WHERE RefreshTokenHash = @hash AND Status = 'ACTIVE'", new { hash });
        if (s is null) return;
        await using var db = sessions.Open(new DataContext { TenantId = s.Value.TenantId, UserId = s.Value.UserId, CorrelationId = "auth" });
        await RevokeAsync(db, s.Value.Id, s.Value.UserId, "LOGOUT", ct);
    }

    public async Task LogoutSessionAsync(SessionPrincipal p, CancellationToken ct = default)
    {
        await using var db = sessions.Open(new DataContext { TenantId = p.TenantId, UserId = p.UserId, CorrelationId = "auth" });
        await RevokeAsync(db, p.SessionId, p.UserId, "LOGOUT", ct);
    }

    /// <summary>Checks an access token's session against the database. Null = reject (revoked, expired, stamp changed, user locked…).</summary>
    public async Task<SessionPrincipal?> ValidateSessionAsync(long tenantId, long userId, long sessionId, Guid stamp, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        await using var lookup = sessions.Open(new DataContext());
        var row = await lookup.Connection.QueryFirstOrDefaultAsync<(long UserId, string Status, DateTime RefreshExpiresAt, Guid SessionStamp, DateTime? StepUpUntil)?>(
            "SELECT UserId, Status, RefreshExpiresAt, SecurityStamp, StepUpUntil FROM core.UserSession WHERE Id = @sessionId", new { sessionId });
        if (row is not { } s || s.UserId != userId || s.Status != "ACTIVE" || s.RefreshExpiresAt <= now || s.SessionStamp != stamp) return null;
        var u = await lookup.Connection.QueryFirstOrDefaultAsync<UserRow>($"SELECT {UserColumns} FROM core.AppUser u WHERE u.Id = @userId", new { userId });
        if (u is null || u.TenantId != tenantId || u.SecurityStamp != stamp || !UsableUser(u, now)) return null;
        var mfaRequired = !u.MfaEnabled && await MfaRequiredByRoleAsync(u.TenantId, u.Id);
        return new SessionPrincipal(u.TenantId, u.Id, sessionId, u.UserType, u.IsTenantAdmin, u.MustChangePassword, s.StepUpUntil, u.CustomerId, u.PartnerId,
            mfaRequired);
    }

    private static readonly byte[] DummyKeyHash = new byte[32];

    /// <summary>
    /// ADR-069: the identity behind a partner API key (X-Api-Key). Null when the key is malformed, unknown, revoked or expired, or its service account
    /// is locked, inactive or deleted, or the tenant is not active. The principal is the client's SYSTEM service account: no session (SessionId 0), never
    /// a step-up (so step-up permissions stay closed) and no two-step sign-in requirement. LastUsedAt is written at most once every 5 minutes.
    /// </summary>
    public async Task<SessionPrincipal?> ValidateApiKeyAsync(string? presented, CancellationToken ct = default)
    {
        if (ApiKeyFormat.Parse(presented) is not { } k) return null;
        var now = clock.UtcNow;
        await using var lookup = sessions.Open(new DataContext());
        var row = await lookup.Connection.QueryFirstOrDefaultAsync<(long Id, long TenantId, long ServiceUserId, byte[] KeyHash, string Status, DateTime? ExpiresAt,
            DateTime? LastUsedAt, string UserType, bool IsLocked, string UserStatus, bool UserDeleted, DateTime? LockoutEndAt, string TenantStatus)?>("""
            SELECT ac.Id, ac.TenantId, ac.ServiceUserId, ac.KeyHash, ac.Status, ac.ExpiresAt, ac.LastUsedAt,
                   u.UserType, u.IsLocked, u.Status AS UserStatus, u.IsDeleted AS UserDeleted, u.LockoutEndAt, t.Status AS TenantStatus
            FROM core.ApiClient ac
            JOIN core.AppUser u ON u.Id = ac.ServiceUserId AND u.TenantId = ac.TenantId
            JOIN core.Tenant t ON t.Id = ac.TenantId
            WHERE ac.KeyPrefix = @Prefix AND ac.IsDeleted = 0;
            """, new { k.Prefix });
        var match = System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(ApiKeyFormat.Hash(k.Secret), row?.KeyHash ?? DummyKeyHash);
        if (row is not { } r || !match) return null;
        if (r.Status != "ACTIVE" || r.ExpiresAt <= now || r.UserType != "SYSTEM" || r.IsLocked || r.UserStatus != "ACTIVE" || r.UserDeleted
            || r.LockoutEndAt > now || r.TenantStatus != "ACTIVE")
            return null;
        if (r.LastUsedAt is null || r.LastUsedAt < now.AddMinutes(-5))
            await lookup.Connection.ExecuteAsync("""
                UPDATE core.ApiClient SET LastUsedAt = @now WHERE Id = @Id AND (LastUsedAt IS NULL OR LastUsedAt < @threshold);
                """, new { r.Id, now, threshold = now.AddMinutes(-5) });
        return new SessionPrincipal(r.TenantId, r.ServiceUserId, 0, "SYSTEM", false, false, null);
    }

    /// <summary>Re-authentication for sensitive permissions (05 §5.3). Wrong passwords count towards the lockout.</summary>
    public async Task<DateTime> StepUpAsync(SessionPrincipal p, string password, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        await using var db = sessions.Open(new DataContext { TenantId = p.TenantId, UserId = p.UserId, CorrelationId = "auth" });
        var u = await db.Connection.QueryFirstAsync<UserRow>($"SELECT {UserColumns} FROM core.AppUser u WHERE u.Id = @UserId", new { p.UserId });
        if (!passwords.Verify(u.PasswordHash, password).Ok)
        {
            await RegisterFailureAsync(db, u, "STEP_UP_FAILED", ct);
            throw new AccessDeniedException("STEP_UP_FAILED", "Xác thực lại không thành công.");
        }
        var until = now.AddMinutes(options.StepUpMinutes);
        await db.InTransactionAsync(async () =>
        {
            await db.Connection.ExecuteAsync("UPDATE core.UserSession SET StepUpUntil = @until WHERE Id = @SessionId AND Status = 'ACTIVE'",
                new { until, p.SessionId }, db.Transaction);
            await Audit(db, "STEP_UP", p.UserId, new { p.SessionId, until });
        }, ct: ct);
        return until;
    }

    /// <summary>
    /// Changes the password, rotates the security stamp (every other session and access token stops working) and returns a new access
    /// token for the current session.
    /// </summary>
    public async Task<IssuedTokens> ChangePasswordAsync(SessionPrincipal p, string currentPassword, string newPassword, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        await using var db = sessions.Open(new DataContext { TenantId = p.TenantId, UserId = p.UserId, CorrelationId = "auth" });
        var u = await db.Connection.QueryFirstAsync<UserRow>($"SELECT {UserColumns} FROM core.AppUser u WHERE u.Id = @UserId", new { p.UserId });
        if (!passwords.Verify(u.PasswordHash, currentPassword).Ok)
        {
            await RegisterFailureAsync(db, u, "PASSWORD_CHANGE_FAILED", ct);
            throw new AccessDeniedException("AUTH_INVALID_CREDENTIALS", "Mật khẩu hiện tại không đúng.");
        }
        passwords.EnsurePolicy(newPassword, u.UserName);
        if (passwords.Verify(u.PasswordHash, newPassword).Ok) throw ValidationException.For("newPassword", "Mật khẩu mới phải khác mật khẩu cũ.");

        var stamp = Guid.NewGuid();
        var expires = await db.InTransactionAsync(async () =>
        {
            await db.Connection.ExecuteAsync("""
                UPDATE core.AppUser SET PasswordHash = @Hash, PasswordChangedAt = @now, MustChangePassword = 0, SecurityStamp = @stamp,
                       UpdatedAt = @now, UpdatedBy = @UserId
                WHERE Id = @UserId;
                UPDATE core.UserSession SET Status = 'REVOKED', RevokedAt = @now, RevokeReason = 'PASSWORD_CHANGED'
                WHERE UserId = @UserId AND Status = 'ACTIVE' AND Id <> @SessionId;
                UPDATE core.UserSession SET SecurityStamp = @stamp WHERE Id = @SessionId;
                """, new { Hash = passwords.Hash(newPassword), now, stamp, p.UserId, p.SessionId }, db.Transaction);
            await Audit(db, "PASSWORD_CHANGED", p.UserId, new { p.SessionId });
            return await db.Connection.ExecuteScalarAsync<DateTime>("SELECT RefreshExpiresAt FROM core.UserSession WHERE Id = @SessionId",
                new { p.SessionId }, db.Transaction);
        }, ct: ct);
        var (access, accessExpires) = tokens.CreateAccessToken(p.TenantId, p.UserId, p.SessionId, stamp, now);
        return new IssuedTokens(access, accessExpires, null, expires, p.TenantId, p.UserId, p.SessionId, false);
    }

    /// <summary>
    /// Self-service password reset, step 1 (ADR-055). Always answers the same way, whether or not the account exists, so it cannot be used
    /// to find accounts; the mail goes out from a background queue so timing does not tell either. The link carries a random token whose
    /// SHA-256 alone is stored; it expires after AuthOptions.PasswordResetMinutes, works once and a new request replaces the old one.
    /// At most one mail per account per minute.
    /// </summary>
    public async Task ForgotPasswordAsync(string tenantCode, string userName, string? ip, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        tenantCode = options.EffectiveTenantCode(tenantCode);   // ADR-128: empty = the tenant of this sign-in address, when configured
        if (string.IsNullOrWhiteSpace(options.PublicWebUrl) || string.IsNullOrWhiteSpace(tenantCode) || string.IsNullOrWhiteSpace(userName)) return;
        UserRow? user;
        DateTime? lastSent;
        await using (var lookup = sessions.Open(new DataContext()))
        {
            user = await lookup.Connection.QueryFirstOrDefaultAsync<UserRow>($"""
                SELECT {UserColumns} FROM core.Tenant t JOIN core.AppUser u ON u.TenantId = t.Id
                WHERE t.TenantCode = @tenantCode AND t.Status = 'ACTIVE' AND u.UserName = @userName AND u.IsDeleted = 0;
                """, new { tenantCode, userName });
            lastSent = user is null ? null : await lookup.Connection.ExecuteScalarAsync<DateTime?>(
                "SELECT PasswordResetSentAt FROM core.AppUser WHERE Id = @Id", new { user.Id });
        }
        // Accounts that cannot sign in with a password (system identities, disabled or administratively locked) get nothing.
        if (user is null || user.UserType == "SYSTEM" || user.IsLocked || user.Status != "ACTIVE" || string.IsNullOrWhiteSpace(user.Email)) return;
        if (lastSent > now.AddMinutes(-1)) return;

        var token = TokenService.NewRefreshToken();
        await using var db = sessions.Open(new DataContext { TenantId = user.TenantId, UserId = user.Id, CorrelationId = "auth" });
        await db.InTransactionAsync(async () =>
        {
            await db.Connection.ExecuteAsync("""
                UPDATE core.AppUser SET PasswordResetHash = @Hash, PasswordResetExpiresAt = @Expires, PasswordResetSentAt = @now WHERE Id = @Id;
                """, new { user.Id, Hash = TokenService.HashRefreshToken(token), Expires = now.AddMinutes(options.PasswordResetMinutes), now }, db.Transaction);
            await Audit(db, "PASSWORD_RESET_REQUESTED", user.Id, new { ip });
        }, ct: ct);
        var link = $"{options.PublicWebUrl.TrimEnd('/')}/auth/reset-password?tenant={Uri.EscapeDataString(tenantCode)}&token={token}";
        email.Enqueue(new EmailMessage(user.Email, "LANDBASE – Đặt lại mật khẩu",
            $"Xin chào {user.UserName},\n\nCó yêu cầu đặt lại mật khẩu cho tài khoản của bạn. Mở liên kết sau trong {options.PasswordResetMinutes} phút " +
            $"để đặt mật khẩu mới (chỉ dùng được một lần):\n\n{link}\n\nNếu bạn không yêu cầu, hãy bỏ qua email này; mật khẩu hiện tại vẫn giữ nguyên.\n"));
    }

    /// <summary>
    /// Self-service password reset, step 2: a valid, unexpired token sets the new password (policy applies), clears the token, the
    /// temporary lockout and the must-change flag, rotates the security stamp and revokes every session. Two-step sign-in stays on.
    /// </summary>
    public async Task ResetPasswordWithTokenAsync(string tenantCode, string token, string newPassword, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var invalid = new AuthenticationFailedException("AUTH_RESET_TOKEN_INVALID", "Liên kết đặt lại mật khẩu không hợp lệ hoặc đã hết hạn.");
        if (string.IsNullOrWhiteSpace(token) || token.Length > 100) throw invalid;
        tenantCode = options.EffectiveTenantCode(tenantCode);   // ADR-128
        var hash = TokenService.HashRefreshToken(token);
        UserRow? user;
        await using (var lookup = sessions.Open(new DataContext()))
        {
            user = await lookup.Connection.QueryFirstOrDefaultAsync<UserRow>($"""
                SELECT {UserColumns} FROM core.Tenant t JOIN core.AppUser u ON u.TenantId = t.Id
                WHERE t.TenantCode = @tenantCode AND t.Status = 'ACTIVE' AND u.PasswordResetHash = @hash AND u.PasswordResetExpiresAt > @now
                  AND u.IsDeleted = 0;
                """, new { tenantCode, hash, now });
        }
        if (user is null || user.UserType == "SYSTEM" || user.IsLocked || user.Status != "ACTIVE") throw invalid;
        passwords.EnsurePolicy(newPassword, user.UserName);
        if (passwords.Verify(user.PasswordHash, newPassword).Ok) throw ValidationException.For("newPassword", "Mật khẩu mới phải khác mật khẩu cũ.");

        await using var db = sessions.Open(new DataContext { TenantId = user.TenantId, UserId = user.Id, CorrelationId = "auth" });
        await db.InTransactionAsync(async () =>
        {
            // The token is consumed by the statement that checks it, so two concurrent uses cannot both succeed.
            if (await db.Connection.ExecuteAsync("""
                    UPDATE core.AppUser SET PasswordHash = @NewHash, PasswordChangedAt = @now, MustChangePassword = 0, SecurityStamp = NEWID(),
                           FailedLoginCount = 0, LockoutEndAt = NULL, PasswordResetHash = NULL, PasswordResetExpiresAt = NULL,
                           UpdatedAt = @now, UpdatedBy = @Id
                    WHERE Id = @Id AND PasswordResetHash = @hash AND PasswordResetExpiresAt > @now;
                    """, new { user.Id, NewHash = passwords.Hash(newPassword), now, hash }, db.Transaction) == 0)
                throw invalid;
            await db.Connection.ExecuteAsync("""
                UPDATE core.UserSession SET Status = 'REVOKED', RevokedAt = @now, RevokeReason = 'PASSWORD_RESET'
                WHERE UserId = @Id AND Status = 'ACTIVE';
                """, new { user.Id, now }, db.Transaction);
            await Audit(db, "PASSWORD_RESET_BY_EMAIL", user.Id, null);
        }, ct: ct);
    }

    /// <summary>
    /// Whether one of the user's active role assignments is for a role marked "requires two-step sign-in" (ADR-058). Which roles is the
    /// tenant administrator's decision (BQ-158); nothing is required by default.
    /// </summary>
    public async Task<bool> MfaRequiredByRoleAsync(long tenantId, long userId)
    {
        await using var db = sessions.Open(new DataContext { TenantId = tenantId, UserId = userId, CorrelationId = "auth" });
        return await db.Connection.ExecuteScalarAsync<bool>("""
            SELECT CAST(CASE WHEN EXISTS (
                SELECT 1 FROM core.RoleAssignment ra JOIN core.Role r ON r.Id = ra.RoleId
                WHERE ra.UserId = @userId AND ra.Status = 'ACTIVE' AND ra.IsDeleted = 0 AND r.IsDeleted = 0 AND r.RequiresMfa = 1
                  AND (ra.ValidFrom IS NULL OR ra.ValidFrom <= CAST(SYSUTCDATETIME() AS date))
                  AND (ra.ValidTo IS NULL OR ra.ValidTo >= CAST(SYSUTCDATETIME() AS date))) THEN 1 ELSE 0 END AS bit);
            """, new { userId });
    }

    /// <summary>Whether the signed-in user receives notification e-mails (ADR-062). Security mail (password reset) is always sent.</summary>
    public async Task<bool> NotifyByEmailAsync(SessionPrincipal p, CancellationToken ct = default)
    {
        await using var db = sessions.Open(new DataContext { TenantId = p.TenantId, UserId = p.UserId, CorrelationId = "auth" });
        return await db.Connection.ExecuteScalarAsync<bool>("SELECT NotifyByEmail FROM core.AppUser WHERE Id = @UserId", new { p.UserId });
    }

    /// <summary>The user's own choice; only their own row, never someone else's.</summary>
    public async Task SetNotifyByEmailAsync(SessionPrincipal p, bool value, CancellationToken ct = default)
    {
        await using var db = sessions.Open(new DataContext { TenantId = p.TenantId, UserId = p.UserId, CorrelationId = "auth" });
        await db.Connection.ExecuteAsync("UPDATE core.AppUser SET NotifyByEmail = @value, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @UserId;",
            new { value, p.UserId });
    }

    private const string MfaPurpose = "core.mfa.totp";
    private byte[] MfaSecret(UserRow u) => Convert.FromBase64String(protector.Decrypt(u.MfaSecretEnc!, MfaPurpose));

    /// <summary>Whether the signed-in user has two-step sign-in turned on.</summary>
    public async Task<bool> MfaEnabledAsync(SessionPrincipal p, CancellationToken ct = default)
    {
        await using var db = sessions.Open(new DataContext { TenantId = p.TenantId, UserId = p.UserId, CorrelationId = "auth" });
        return await db.Connection.ExecuteScalarAsync<bool>("SELECT MfaEnabled FROM core.AppUser WHERE Id = @UserId", new { p.UserId });
    }

    /// <summary>
    /// Starts turning on two-step sign-in: checks the password, stores a new secret (encrypted, not yet active) and returns it once. Until it
    /// is confirmed with a code, sign-in is unchanged. Refused while already on (turn it off first).
    /// </summary>
    public async Task<MfaSetup> MfaSetupAsync(SessionPrincipal p, string password, CancellationToken ct = default)
    {
        await using var db = sessions.Open(new DataContext { TenantId = p.TenantId, UserId = p.UserId, CorrelationId = "auth" });
        var u = await db.Connection.QueryFirstAsync<UserRow>($"SELECT {UserColumns} FROM core.AppUser u WHERE u.Id = @UserId", new { p.UserId });
        await CheckPasswordAsync(db, u, password, "MFA_SETUP_FAILED", ct);
        if (u.MfaEnabled) throw new ConflictException("Xác thực hai bước đang bật; tắt trước khi đăng ký thiết bị mới.", "MFA_ALREADY_ENABLED");
        var secret = Totp.NewSecret();
        await db.InTransactionAsync(async () =>
        {
            await db.Connection.ExecuteAsync("UPDATE core.AppUser SET MfaSecretEnc = @enc, MfaLastStep = NULL WHERE Id = @UserId AND MfaEnabled = 0",
                new { enc = protector.Encrypt(Convert.ToBase64String(secret), MfaPurpose), p.UserId }, db.Transaction);
            await Audit(db, "MFA_SETUP_STARTED", p.UserId, null);
        }, ct: ct);
        return new MfaSetup(Totp.Base32(secret), Totp.Uri("LandBase", u.UserName, secret));
    }

    /// <summary>Confirms the authenticator with a current code; from then on every sign-in needs a code.</summary>
    public async Task<IReadOnlyList<string>> MfaEnableAsync(SessionPrincipal p, string code, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        await using var db = sessions.Open(new DataContext { TenantId = p.TenantId, UserId = p.UserId, CorrelationId = "auth" });
        var u = await db.Connection.QueryFirstAsync<UserRow>($"SELECT {UserColumns} FROM core.AppUser u WHERE u.Id = @UserId", new { p.UserId });
        if (u.MfaEnabled) throw new ConflictException("Xác thực hai bước đã bật.", "MFA_ALREADY_ENABLED");
        if (u.MfaSecretEnc is null) throw new ConflictException("Chưa tạo mã bí mật – bắt đầu đăng ký lại.", "MFA_NOT_SET_UP");
        var step = Totp.Verify(MfaSecret(u), code, now, u.MfaLastStep);
        if (step is null)
        {
            await RegisterFailureAsync(db, u, "MFA_FAILED", ct);
            throw ValidationException.For("code", "Mã xác thực không đúng.");
        }
        var (codes, json) = NewRecoveryCodes(p.UserId);
        await db.InTransactionAsync(async () =>
        {
            await db.Connection.ExecuteAsync("""
                UPDATE core.AppUser SET MfaEnabled = 1, MfaEnabledAt = @now, MfaLastStep = @step, MfaRecoveryJson = @json, UpdatedAt = @now, UpdatedBy = @UserId
                WHERE Id = @UserId AND MfaEnabled = 0;
                """, new { now, step, json, p.UserId }, db.Transaction);
            await Audit(db, "MFA_ENABLED", p.UserId, null);
        }, ct: ct);
        return codes;
    }

    /// <summary>Replaces the recovery codes (password + a current authenticator code); the old ones stop working. Shown once.</summary>
    public async Task<IReadOnlyList<string>> MfaRegenerateRecoveryCodesAsync(SessionPrincipal p, string password, string code, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        await using var db = sessions.Open(new DataContext { TenantId = p.TenantId, UserId = p.UserId, CorrelationId = "auth" });
        var u = await db.Connection.QueryFirstAsync<UserRow>($"SELECT {UserColumns} FROM core.AppUser u WHERE u.Id = @UserId", new { p.UserId });
        await CheckPasswordAsync(db, u, password, "MFA_RECOVERY_FAILED", ct);
        if (!u.MfaEnabled) throw new ConflictException("Xác thực hai bước chưa bật.", "MFA_NOT_ENABLED");
        var step = Totp.Verify(MfaSecret(u), code, now, u.MfaLastStep);
        if (step is null)
        {
            await RegisterFailureAsync(db, u, "MFA_FAILED", ct);
            throw ValidationException.For("code", "Mã xác thực không đúng.");
        }
        var (codes, json) = NewRecoveryCodes(p.UserId);
        await db.InTransactionAsync(async () =>
        {
            await db.Connection.ExecuteAsync("UPDATE core.AppUser SET MfaRecoveryJson = @json, MfaLastStep = @step, UpdatedAt = @now, UpdatedBy = @UserId WHERE Id = @UserId;",
                new { json, step, now, p.UserId }, db.Transaction);
            await Audit(db, "MFA_RECOVERY_CODES_REGENERATED", p.UserId, null);
        }, ct: ct);
        return codes;
    }

    /// <summary>How many unused recovery codes the signed-in user has (0 when two-step sign-in is off).</summary>
    public async Task<(bool Enabled, int RecoveryCodesLeft)> MfaStatusAsync(SessionPrincipal p, CancellationToken ct = default)
    {
        await using var db = sessions.Open(new DataContext { TenantId = p.TenantId, UserId = p.UserId, CorrelationId = "auth" });
        var (enabled, json) = await db.Connection.QueryFirstAsync<(bool, string?)>("SELECT MfaEnabled, MfaRecoveryJson FROM core.AppUser WHERE Id = @UserId", new { p.UserId });
        return (enabled, enabled ? RecoveryCodes(json).Count : 0);
    }

    private const int RecoveryCodeCount = 10;
    private static (IReadOnlyList<string> Codes, string Json) NewRecoveryCodes(long userId)
    {
        var codes = Enumerable.Range(0, RecoveryCodeCount).Select(_ => Totp.NewRecoveryCode()).ToList();
        var hashes = codes.Select(c => Totp.HashRecoveryCode(userId, Totp.NormaliseRecoveryCode(c)!)).ToList();
        return (codes, System.Text.Json.JsonSerializer.Serialize(hashes));
    }
    private static List<string> RecoveryCodes(string? json) =>
        string.IsNullOrEmpty(json) ? [] : System.Text.Json.JsonSerializer.Deserialize<List<string>>(json) ?? [];

    /// <summary>Turns two-step sign-in off: needs the password and a current code. (A lost device is reset by a user administrator.)</summary>
    public async Task MfaDisableAsync(SessionPrincipal p, string password, string code, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        await using var db = sessions.Open(new DataContext { TenantId = p.TenantId, UserId = p.UserId, CorrelationId = "auth" });
        var u = await db.Connection.QueryFirstAsync<UserRow>($"SELECT {UserColumns} FROM core.AppUser u WHERE u.Id = @UserId", new { p.UserId });
        await CheckPasswordAsync(db, u, password, "MFA_DISABLE_FAILED", ct);
        if (!u.MfaEnabled) throw new ConflictException("Xác thực hai bước chưa bật.", "MFA_NOT_ENABLED");
        if (await MfaRequiredByRoleAsync(p.TenantId, p.UserId))
            throw new BusinessRuleException("MFA_REQUIRED_BY_ROLE", "Vai trò của bạn bắt buộc xác thực hai bước; không thể tắt.");
        if (Totp.Verify(MfaSecret(u), code, now, u.MfaLastStep) is null)
        {
            await RegisterFailureAsync(db, u, "MFA_FAILED", ct);
            throw ValidationException.For("code", "Mã xác thực không đúng.");
        }
        await db.InTransactionAsync(async () =>
        {
            await db.Connection.ExecuteAsync("""
                UPDATE core.AppUser SET MfaEnabled = 0, MfaSecretEnc = NULL, MfaEnabledAt = NULL, MfaLastStep = NULL, MfaRecoveryJson = NULL, UpdatedAt = @now, UpdatedBy = @UserId
                WHERE Id = @UserId;
                """, new { now, p.UserId }, db.Transaction);
            await Audit(db, "MFA_DISABLED", p.UserId, null);
        }, ct: ct);
    }

    private async Task CheckPasswordAsync(DbSession db, UserRow u, string password, string failureAction, CancellationToken ct)
    {
        if (passwords.Verify(u.PasswordHash, password).Ok) return;
        await RegisterFailureAsync(db, u, failureAction, ct);
        throw new AccessDeniedException("AUTH_INVALID_CREDENTIALS", "Mật khẩu không đúng.");
    }

    private static bool UsableUser(UserRow u, DateTime now) =>
        !u.IsDeleted && !u.IsLocked && u.Status == "ACTIVE" && u.UserType != "SYSTEM" && !(u.LockoutEndAt > now);

    private async Task RegisterFailureAsync(DbSession db, UserRow user, string action, CancellationToken ct)
    {
        await db.InTransactionAsync(async () =>
        {
            var locked = await db.Connection.ExecuteScalarAsync<int>("""
                UPDATE core.AppUser
                SET FailedLoginCount = CASE WHEN FailedLoginCount + 1 >= @Max THEN 0 ELSE FailedLoginCount + 1 END,
                    LockoutEndAt     = CASE WHEN FailedLoginCount + 1 >= @Max THEN DATEADD(minute, @Minutes, SYSUTCDATETIME()) ELSE LockoutEndAt END
                OUTPUT CASE WHEN inserted.LockoutEndAt > SYSUTCDATETIME() THEN 1 ELSE 0 END
                WHERE Id = @Id;
                """, new { user.Id, Max = options.MaxFailedLogins, Minutes = options.LockoutMinutes }, db.Transaction);
            await Audit(db, locked == 1 ? "ACCOUNT_LOCKED_OUT" : action, user.Id, null);
        }, ct: ct);
    }

    private async Task RevokeAsync(DbSession db, long sessionId, long userId, string reason, CancellationToken ct) =>
        await db.InTransactionAsync(async () =>
        {
            await db.Connection.ExecuteAsync("""
                UPDATE core.UserSession SET Status = 'REVOKED', RevokedAt = SYSUTCDATETIME(), RevokeReason = @reason
                WHERE Id = @sessionId AND Status = 'ACTIVE';
                """, new { sessionId, reason }, db.Transaction);
            await Audit(db, "SESSION_REVOKED", userId, new { sessionId, reason });
        }, ct: ct);

    private static Task Audit(DbSession db, string action, long userId, object? after) =>
        new AuditWriter(db, new FixedContext(db)).WriteAsync(action, "core.AppUser", userId, null, after);

    private static AuthenticationFailedException Invalid() =>
        new("UNAUTHORIZED", "Phiên đăng nhập không hợp lệ hoặc đã hết hạn.");

    private AccessDeniedException Locked() =>
        new("AUTH_ACCOUNT_LOCKED", $"Tài khoản đang bị khóa. Vui lòng thử lại sau hoặc liên hệ quản trị.");

    private static string? Truncate(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

    /// <summary>Exposes the data context a <see cref="DbSession"/> was opened with.</summary>
    private sealed class FixedContext(DbSession db) : IDataContextAccessor
    {
        public DataContext Current => db.Context;
    }
}
