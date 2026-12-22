using System.Security.Cryptography;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.Logging;

namespace LandBase.Platform.Identity;

/// <summary>A new QR sign-in request: the code goes into the QR, the poll secret stays in the requesting browser, the number is shown beside the QR.</summary>
public sealed record QrStartResult(string Code, string PollSecret, int MatchNumber, DateTime ExpiresAt, int ExpiresInSeconds);

/// <summary>State of a QR request for the computer; <see cref="Tokens"/> only on the one poll that consumes an approved request.</summary>
public sealed record QrPollResult(string Status, IssuedTokens? Tokens);

/// <summary>What the phone shows before approving: where the request comes from and three numbers, one of which is on the computer's screen.</summary>
public sealed record QrScanResult(string? RequestIp, string? Device, DateTime CreatedAt, DateTime ExpiresAt, IReadOnlyList<int> NumberChoices);

/// <summary>
/// QR sign-in (ADR-128): a computer is signed in by approving on a phone that is already signed in. Ported from the ConBase design.
/// <list type="bullet">
/// <item>The QR carries only a random one-time code (256 bits, only its SHA-256 is stored). No token ever goes into the QR, a URL or a log.</item>
/// <item>The computer polls with a separate secret it never displays; only that holder receives the new session (no session fixation / login CSRF).</item>
/// <item>The phone binds the request (first scanner wins), must pick the number shown on the computer, and approves explicitly.</item>
/// <item>Every transition is a conditional UPDATE: approve, reject, cancel, expire and consume cannot race into a double sign-in.</item>
/// <item>The new session is an ordinary core.UserSession of the approving account (same tenant, same refresh-token rotation, same access token
/// format), created by the same code as the password sign-in; the account must still be usable (not locked / locked out / inactive, active tenant)
/// and the approving phone session must still be active when the computer collects it.</item>
/// <item>Short lifetime (Auth:QrLifetimeSeconds, 120 s), the computer collects within Auth:QrCollectSeconds after approval; starting requests is
/// rate-limited per IP by the API (RateLimit:QrStartPerTenMinutes). Each step is written to the approver's audit log (QR_LOGIN_*).</item>
/// </list>
/// </summary>
public sealed partial class AuthService
{
    public const string QrPending = "PENDING", QrScanned = "SCANNED", QrApproved = "APPROVED", QrRejected = "REJECTED", QrExpired = "EXPIRED",
        QrConsumed = "CONSUMED", QrCancelled = "CANCELLED";

    private sealed record QrRow(long Id, byte MatchNumber, string Status, string? TenantCode, string? RequestIp, string? RequestUserAgent, int ScanCount,
        long? ScannedByUserId, long? ApprovedByUserId, long? ApprovedTenantId, long? ApproverSessionId, DateTime ExpiresAt, DateTime CreatedAt);

    private const string QrSelect = """
        SELECT Id, MatchNumber, Status, TenantCode, RequestIp, RequestUserAgent, ScanCount, ScannedByUserId, ApprovedByUserId, ApprovedTenantId,
               ApproverSessionId, ExpiresAt, CreatedAt
        FROM core.QrLoginRequest
        """;

    private static AuthenticationFailedException QrPollInvalid() => new("QR_INVALID", "Yêu cầu đăng nhập bằng mã QR không hợp lệ.");
    private static BusinessRuleException QrInvalid() => new("QR_INVALID", "Mã QR đã hết hạn hoặc đã được xử lý. Hãy tạo mã mới trên máy tính.");

    // ------------------------------------------------------------------ computer (anonymous)

    /// <summary>Creates a request. <paramref name="tenantCode"/> (or Auth:DefaultTenantCode) restricts who may approve it to that tenant.</summary>
    public async Task<QrStartResult> QrStartAsync(string? tenantCode, string? ip, string? userAgent, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var tenant = options.EffectiveTenantCode(tenantCode).Trim();
        if (tenant.Length > 50) throw ValidationException.For("tenantCode", "Mã doanh nghiệp không hợp lệ.");
        var code = TokenService.NewRefreshToken();
        var poll = TokenService.NewRefreshToken();
        var match = RandomNumberGenerator.GetInt32(10, 100);
        var expires = now.AddSeconds(options.QrLifetimeSeconds);
        await using var db = sessions.Open(new DataContext());
        await db.Connection.ExecuteAsync("""
            INSERT core.QrLoginRequest (CodeHash, PollHash, MatchNumber, Status, TenantCode, RequestIp, RequestUserAgent, ExpiresAt, CreatedAt, UpdatedAt)
            VALUES (@CodeHash, @PollHash, @match, 'PENDING', @tenant, @ip, @ua, @expires, @now, @now);
            """, new { CodeHash = TokenService.HashRefreshToken(code), PollHash = TokenService.HashRefreshToken(poll), match = (byte)match,
                       tenant = tenant.Length == 0 ? null : tenant, ip = Truncate(ip, 64), ua = Truncate(userAgent, 300), expires, now });
        return new QrStartResult(code, poll, match, expires, options.QrLifetimeSeconds);
    }

    /// <summary>
    /// The computer asks for the state. On the first poll after approval the request is consumed and a session is issued; every later poll (or a
    /// replayed poll secret) finds CONSUMED and gets no tokens.
    /// </summary>
    public async Task<QrPollResult> QrPollAsync(string? pollSecret, string? ip, string? userAgent, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var qr = await FindQrByPollAsync(pollSecret);
        if (qr.Status is QrPending or QrScanned or QrApproved && qr.ExpiresAt <= now)
        {
            await ExpireQrAsync(qr.Id, now);
            return new QrPollResult(QrExpired, null);
        }
        if (qr.Status != QrApproved) return new QrPollResult(qr.Status, null);

        // The approving account and its phone session must still be good now, not only when it approved.
        UserRow? user;
        (string Status, DateTime RefreshExpiresAt, Guid Stamp)? phone;
        string? tenantStatus;
        await using (var lookup = sessions.Open(new DataContext()))
        {
            user = await lookup.Connection.QueryFirstOrDefaultAsync<UserRow>($"SELECT {UserColumns} FROM core.AppUser u WHERE u.Id = @Id",
                new { Id = qr.ApprovedByUserId });
            phone = await lookup.Connection.QueryFirstOrDefaultAsync<(string, DateTime, Guid)?>(
                "SELECT Status, RefreshExpiresAt, SecurityStamp FROM core.UserSession WHERE Id = @Id AND UserId = @UserId",
                new { Id = qr.ApproverSessionId, UserId = qr.ApprovedByUserId });
            tenantStatus = await lookup.Connection.ExecuteScalarAsync<string?>("SELECT Status FROM core.Tenant WHERE Id = @Id", new { Id = qr.ApprovedTenantId });
        }
        if (user is null || user.TenantId != qr.ApprovedTenantId) throw QrPollInvalid();

        await using var db = sessions.Open(new DataContext { TenantId = user.TenantId, UserId = user.Id, CorrelationId = "auth" });
        var blocked = !UsableUser(user, now) ? "account not usable" : tenantStatus != "ACTIVE" ? "tenant not active"
            : phone is not { } ph || ph.Status != "ACTIVE" || ph.RefreshExpiresAt <= now || ph.Stamp != user.SecurityStamp ? "approving session ended"
            : null;
        if (blocked is not null)
        {
            await db.InTransactionAsync(async () =>
            {
                if (await db.Connection.ExecuteAsync("""
                        UPDATE core.QrLoginRequest SET Status = 'REJECTED', RejectedAt = @now, UpdatedAt = @now WHERE Id = @Id AND Status = 'APPROVED';
                        """, new { qr.Id, now }, db.Transaction) == 1)
                    await Audit(db, "QR_LOGIN_BLOCKED", user.Id, new { qrId = qr.Id, reason = blocked, ip });
            }, ct: ct);
            return new QrPollResult(QrRejected, null);
        }

        var refresh = TokenService.NewRefreshToken();
        var refreshExpires = now.AddDays(options.RefreshTokenDays);
        long sessionId;
        try
        {
            sessionId = await db.InTransactionAsync(async () =>
            {
                // Exactly once: the first statement takes the request; a concurrent or replayed poll changes no row and gets nothing.
                if (await db.Connection.ExecuteAsync("""
                        UPDATE core.QrLoginRequest SET Status = 'CONSUMED', ConsumedAt = @now, UpdatedAt = @now
                        WHERE Id = @Id AND Status = 'APPROVED' AND ExpiresAt > @now;
                        """, new { qr.Id, now }, db.Transaction) == 0)
                    throw new QrNotConsumedException();
                var id = await InsertSessionAsync(db, user, refresh, refreshExpires, ip, userAgent);
                await db.Connection.ExecuteAsync("""
                    UPDATE core.QrLoginRequest SET IssuedSessionId = @id WHERE Id = @qrId;
                    UPDATE core.AppUser SET LastLoginAt = @now WHERE Id = @UserId;
                    """, new { id, qrId = qr.Id, now, UserId = user.Id }, db.Transaction);
                await Audit(db, "LOGIN_QR", user.Id, new { sessionId = id, qrId = qr.Id, approverSessionId = qr.ApproverSessionId, ip });
                return id;
            }, ct: ct);
        }
        catch (QrNotConsumedException)
        {
            await using var again = sessions.Open(new DataContext());
            var status = await again.Connection.ExecuteScalarAsync<string?>("SELECT Status FROM core.QrLoginRequest WHERE Id = @Id", new { qr.Id });
            return new QrPollResult(status is null or QrApproved ? QrExpired : status, null);
        }
        var (access, accessExpires) = tokens.CreateAccessToken(user.TenantId, user.Id, sessionId, user.SecurityStamp, now);
        return new QrPollResult(QrConsumed, new IssuedTokens(access, accessExpires, refresh, refreshExpires, user.TenantId, user.Id, sessionId,
            user.MustChangePassword));
    }

    /// <summary>The computer gives up (closes the tab, switches to password). Returns the resulting state.</summary>
    public async Task<string> QrCancelAsync(string? pollSecret, CancellationToken ct = default)
    {
        var qr = await FindQrByPollAsync(pollSecret);
        await using var db = sessions.Open(new DataContext());
        return await db.Connection.ExecuteAsync("""
            UPDATE core.QrLoginRequest SET Status = 'CANCELLED', UpdatedAt = @now WHERE Id = @Id AND Status IN ('PENDING', 'SCANNED');
            """, new { qr.Id, now = clock.UtcNow }) == 1 ? QrCancelled : qr.Status;
    }

    private async Task<QrRow> FindQrByPollAsync(string? pollSecret)
    {
        if (string.IsNullOrWhiteSpace(pollSecret) || pollSecret.Length > 100) throw QrPollInvalid();
        await using var lookup = sessions.Open(new DataContext());
        return await lookup.Connection.QueryFirstOrDefaultAsync<QrRow>($"{QrSelect} WHERE PollHash = @hash",
            new { hash = TokenService.HashRefreshToken(pollSecret) }) ?? throw QrPollInvalid();
    }

    private async Task ExpireQrAsync(long id, DateTime now)
    {
        await using var db = sessions.Open(new DataContext());
        await db.Connection.ExecuteAsync("""
            UPDATE core.QrLoginRequest SET Status = 'EXPIRED', UpdatedAt = @now
            WHERE Id = @id AND Status IN ('PENDING', 'SCANNED', 'APPROVED') AND ExpiresAt <= @now;
            """, new { id, now });
    }

    private sealed class QrNotConsumedException : Exception;

    // ------------------------------------------------------------------ phone (signed in)

    /// <summary>The phone opened the QR: binds the request to this account (first scanner wins) and returns three numbers to choose from.</summary>
    public async Task<QrScanResult> QrScanAsync(SessionPrincipal p, string? code, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var qr = await LoadQrForPhoneAsync(p, code, now);
        await using var db = sessions.Open(new DataContext { TenantId = p.TenantId, UserId = p.UserId, CorrelationId = "auth" });
        if (qr.ScannedByUserId is { } other && other != p.UserId)
        {
            await Audit(db, "QR_LOGIN_SCAN_CONFLICT", p.UserId, new { qrId = qr.Id, desktopIp = qr.RequestIp });
            throw new ConflictException("Mã QR này đã được quét bằng một tài khoản khác. Hãy tạo mã mới trên máy tính.", "QR_ALREADY_SCANNED");
        }
        var bound = await db.InTransactionAsync(async () =>
        {
            if (await db.Connection.ExecuteAsync("""
                    UPDATE core.QrLoginRequest SET Status = 'SCANNED', ScannedByUserId = @UserId, ScannedAt = COALESCE(ScannedAt, @now),
                           ScanCount = ScanCount + 1, UpdatedAt = @now
                    WHERE Id = @Id AND Status IN ('PENDING', 'SCANNED') AND ExpiresAt > @now AND ScanCount < @max
                      AND (ScannedByUserId IS NULL OR ScannedByUserId = @UserId);
                    """, new { qr.Id, p.UserId, now, max = options.QrMaxScans }, db.Transaction) == 0) return false;
            await Audit(db, "QR_LOGIN_SCANNED", p.UserId, new { qrId = qr.Id, desktopIp = qr.RequestIp, sessionId = p.SessionId });
            return true;
        }, ct: ct);
        if (!bound) throw QrInvalid();
        // Three choices, one correct: approving requires looking at the computer's screen (stops blind or phished approvals).
        var choices = new HashSet<int> { qr.MatchNumber };
        while (choices.Count < 3) choices.Add(RandomNumberGenerator.GetInt32(10, 100));
        var shuffled = choices.OrderBy(_ => RandomNumberGenerator.GetInt32(int.MaxValue)).ToList();
        return new QrScanResult(qr.RequestIp, DeviceName(qr.RequestUserAgent), qr.CreatedAt, qr.ExpiresAt, shuffled);
    }

    /// <summary>The phone approves with the number it picked. A wrong number cancels the request for good (QR_MATCH_FAILED).</summary>
    public async Task QrApproveAsync(SessionPrincipal p, string? code, int matchNumber, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var qr = await LoadQrForPhoneAsync(p, code, now);
        if (qr.Status != QrScanned || qr.ScannedByUserId != p.UserId)
            throw new BusinessRuleException("QR_NOT_SCANNED", "Hãy quét mã QR bằng chính tài khoản này trước khi xác nhận.");
        await using var db = sessions.Open(new DataContext { TenantId = p.TenantId, UserId = p.UserId, CorrelationId = "auth" });
        if (matchNumber != qr.MatchNumber)
        {
            await db.InTransactionAsync(async () =>
            {
                await db.Connection.ExecuteAsync("""
                    UPDATE core.QrLoginRequest SET Status = 'REJECTED', RejectedAt = @now, UpdatedAt = @now
                    WHERE Id = @Id AND Status = 'SCANNED' AND ScannedByUserId = @UserId;
                    """, new { qr.Id, p.UserId, now }, db.Transaction);
                await Audit(db, "QR_LOGIN_MATCH_FAILED", p.UserId, new { qrId = qr.Id, desktopIp = qr.RequestIp, sessionId = p.SessionId });
            }, ct: ct);
            logger.LogWarning("QR sign-in {QrId} rejected: wrong confirmation number chosen by user {UserId}", qr.Id, p.UserId);
            throw new BusinessRuleException("QR_MATCH_FAILED", "Số xác nhận không khớp. Yêu cầu đăng nhập đã bị hủy để bảo vệ tài khoản.");
        }
        // Same account checks as a password sign-in (the phone session itself was validated for this request).
        var u = await db.Connection.QueryFirstAsync<UserRow>($"SELECT {UserColumns} FROM core.AppUser u WHERE u.Id = @UserId", new { p.UserId });
        if (!UsableUser(u, now)) throw Locked();
        if (u.MustChangePassword || (!u.MfaEnabled && await MfaRequiredByRoleAsync(p.TenantId, p.UserId)))
            throw new BusinessRuleException("QR_ACCOUNT_NOT_READY",
                "Tài khoản cần đổi mật khẩu hoặc bật xác thực hai bước trước khi xác nhận đăng nhập cho máy tính khác.");
        var ok = await db.InTransactionAsync(async () =>
        {
            if (await db.Connection.ExecuteAsync("""
                    UPDATE core.QrLoginRequest SET Status = 'APPROVED', ApprovedByUserId = @UserId, ApprovedTenantId = @TenantId, ApproverSessionId = @SessionId,
                           ApprovedAt = @now, ExpiresAt = @collectBy, UpdatedAt = @now
                    WHERE Id = @Id AND Status = 'SCANNED' AND ScannedByUserId = @UserId AND MatchNumber = @match AND ExpiresAt > @now;
                    """, new { qr.Id, p.UserId, p.TenantId, p.SessionId, now, collectBy = now.AddSeconds(options.QrCollectSeconds), match = (byte)matchNumber },
                    db.Transaction) == 0) return false;
            await Audit(db, "QR_LOGIN_APPROVED", p.UserId, new { qrId = qr.Id, desktopIp = qr.RequestIp, sessionId = p.SessionId });
            return true;
        }, ct: ct);
        if (!ok) throw QrInvalid();
    }

    /// <summary>The phone refuses the request ("this was not me").</summary>
    public async Task QrRejectAsync(SessionPrincipal p, string? code, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var qr = await LoadQrForPhoneAsync(p, code, now);
        await using var db = sessions.Open(new DataContext { TenantId = p.TenantId, UserId = p.UserId, CorrelationId = "auth" });
        var ok = await db.InTransactionAsync(async () =>
        {
            if (await db.Connection.ExecuteAsync("""
                    UPDATE core.QrLoginRequest SET Status = 'REJECTED', RejectedAt = @now, UpdatedAt = @now
                    WHERE Id = @Id AND Status = 'SCANNED' AND ScannedByUserId = @UserId;
                    """, new { qr.Id, p.UserId, now }, db.Transaction) == 0) return false;
            await Audit(db, "QR_LOGIN_REJECTED", p.UserId, new { qrId = qr.Id, desktopIp = qr.RequestIp, sessionId = p.SessionId });
            return true;
        }, ct: ct);
        if (!ok) throw QrInvalid();
    }

    private async Task<QrRow> LoadQrForPhoneAsync(SessionPrincipal p, string? code, DateTime now)
    {
        // The code is a 256-bit random value looked up by its hash: guessing or enumerating codes is not feasible.
        if (string.IsNullOrWhiteSpace(code) || code.Length > 100) throw new BusinessRuleException("QR_INVALID", "Mã QR không hợp lệ.");
        if (p.UserType == "SYSTEM" || p.SessionId <= 0) throw new AccessDeniedException("QR_NOT_ALLOWED", "Tài khoản này không dùng được đăng nhập bằng mã QR.");
        QrRow? qr;
        string? approverTenantCode;
        await using (var lookup = sessions.Open(new DataContext()))
        {
            qr = await lookup.Connection.QueryFirstOrDefaultAsync<QrRow>($"{QrSelect} WHERE CodeHash = @hash",
                new { hash = TokenService.HashRefreshToken(code.Trim()) });
            approverTenantCode = await lookup.Connection.ExecuteScalarAsync<string?>("SELECT TenantCode FROM core.Tenant WHERE Id = @TenantId", new { p.TenantId });
        }
        if (qr is null) throw new BusinessRuleException("QR_INVALID", "Mã QR không hợp lệ hoặc đã hết hạn.");
        if (qr.Status is not (QrPending or QrScanned) || qr.ExpiresAt <= now)
        {
            if (qr.Status is QrPending or QrScanned) await ExpireQrAsync(qr.Id, now);
            throw QrInvalid();
        }
        if (qr.TenantCode is not null && !string.Equals(qr.TenantCode, approverTenantCode, StringComparison.OrdinalIgnoreCase))
        {
            await using var db = sessions.Open(new DataContext { TenantId = p.TenantId, UserId = p.UserId, CorrelationId = "auth" });
            await Audit(db, "QR_LOGIN_WRONG_TENANT", p.UserId, new { qrId = qr.Id, desktopIp = qr.RequestIp });
            throw new BusinessRuleException("QR_WRONG_TENANT", "Yêu cầu đăng nhập này thuộc doanh nghiệp khác.");
        }
        return qr;
    }

    /// <summary>A short, human description of the requesting browser ("Chrome trên Windows"); never used for a security decision.</summary>
    internal static string? DeviceName(string? ua)
    {
        if (string.IsNullOrWhiteSpace(ua)) return null;
        var browser = ua.Contains("Edg/", StringComparison.Ordinal) ? "Edge"
            : ua.Contains("OPR/", StringComparison.Ordinal) ? "Opera"
            : ua.Contains("Firefox/", StringComparison.Ordinal) ? "Firefox"
            : ua.Contains("Chrome/", StringComparison.Ordinal) ? "Chrome"
            : ua.Contains("Safari/", StringComparison.Ordinal) ? "Safari" : "Trình duyệt";
        var os = ua.Contains("Windows", StringComparison.Ordinal) ? "Windows"
            : ua.Contains("Android", StringComparison.Ordinal) ? "Android"
            : ua.Contains("iPhone", StringComparison.Ordinal) || ua.Contains("iPad", StringComparison.Ordinal) ? "iOS"
            : ua.Contains("Mac OS X", StringComparison.Ordinal) ? "macOS"
            : ua.Contains("Linux", StringComparison.Ordinal) ? "Linux" : null;
        return os is null ? browser : $"{browser} trên {os}";
    }
}
