using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Authorization;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Api;

/// <summary>
/// Idempotency-Key for POST (06 §1, ADR-053). A key is claimed per (tenant, user, key) by inserting a placeholder before the handler runs, so
/// two concurrent sends cannot both execute (the second gets IDEMPOTENCY_IN_PROGRESS). A successful (2xx) answer is stored for 24 h and replayed
/// for the same request; the same key with a different request is 422 IDEMPOTENCY_KEY_REUSED. A business / validation error releases the key so
/// the user can retry; an unexpected failure keeps it "in progress" (it may have happened after the commit).
/// Not applied to sign-in / account routes, the AI assistant (streamed, writes nothing to business data) or to answers marked no-store (revealed personal data is never written to this table).
/// If the process stops after the business change but before the answer is stored, the key stays "in progress" until it expires:
/// the operation is never executed twice.
/// </summary>
internal sealed class IdempotencyMiddleware(RequestDelegate next, IConfiguration configuration)
{
    /// <summary>Every signed-in business POST must carry a key (428 otherwise; ADR-060, widened by ADR-063 from numbered documents to all POSTs).
    /// On by default; "Idempotency:Enforce=false" turns it off.</summary>
    private readonly bool _enforce = configuration.GetValue("Idempotency:Enforce", true);

    public const string HeaderName = "Idempotency-Key";
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);
    private const int MaxStoredBytes = 1 << 20;

    private static bool Exempt(string path) =>
        path.StartsWith("/api/v1/auth", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/api/v1/security", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/v1/ai/", StringComparison.OrdinalIgnoreCase);

    public async Task InvokeAsync(HttpContext http, ICurrentUser user, DbSessionFactory sessions, IClock clock)
    {
        var key = http.Request.Headers[HeaderName].ToString();
        var path = http.Request.Path.Value ?? "";
        // Enforced: every signed-in business POST carries a key (sign-in / account / security / AI routes excepted, as below).
        if (string.IsNullOrEmpty(key) && _enforce && HttpMethods.IsPost(http.Request.Method) && user.IsAuthenticated && !Exempt(path))
            throw new PayloadRejectedException("IDEMPOTENCY_KEY_REQUIRED",
                "Thiếu khóa chống gửi trùng (Idempotency-Key) cho thao tác tạo chứng từ. Hãy tải lại trang rồi thử lại.", StatusCodes.Status428PreconditionRequired);
        if (string.IsNullOrEmpty(key) || !HttpMethods.IsPost(http.Request.Method) || !user.IsAuthenticated
            || Exempt(path))
        {
            await next(http);
            return;
        }
        if (key.Length is < 16 or > 64 || !key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw ValidationException.For(HeaderName, "Khóa 16–64 ký tự: chữ, số, '-' hoặc '_'.");

        http.Request.EnableBuffering();
        byte[] hash;
        using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            sha.AppendData(Encoding.UTF8.GetBytes($"POST {path}{http.Request.QueryString} LE={http.Request.Headers[LegalEntityContext.HeaderName]}\n"));
            var buffer = new byte[8192];
            int n;
            while ((n = await http.Request.Body.ReadAsync(buffer, http.RequestAborted)) > 0) sha.AppendData(buffer, 0, n);
            hash = sha.GetHashAndReset();
        }
        http.Request.Body.Position = 0;

        var tenantId = user.TenantId;
        var userId = user.UserId;
        var ctx = DataContext.ForUser(tenantId, userId, user.LegalEntityIds, http.TraceIdentifier);
        var now = clock.UtcNow;
        long recordId;
        await using (var db = sessions.Open(ctx))
        {
            await db.Connection.ExecuteAsync("""
                DELETE FROM core.IdempotencyRecord WHERE TenantId = @tenantId AND UserId = @userId AND IdemKey = @key AND ExpiresAt < @now;
                """, new { tenantId, userId, key, now });
            try
            {
                recordId = await db.Connection.ExecuteScalarAsync<long>("""
                    INSERT core.IdempotencyRecord (TenantId, IdemKey, UserId, Method, Path, RequestHash, StatusCode, ExpiresAt, CreatedBy)
                    OUTPUT INSERTED.Id VALUES (@tenantId, @key, @userId, 'POST', @path, @hash, 0, @expires, @userId);
                    """, new { tenantId, key, userId, path = path.Length > 300 ? path[..300] : path, hash, expires = now.Add(Lifetime) });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                var prior = await db.Connection.QuerySingleAsync<(byte[] RequestHash, short StatusCode, string? ResponseJson)>("""
                    SELECT RequestHash, StatusCode, ResponseJson FROM core.IdempotencyRecord
                    WHERE TenantId = @tenantId AND UserId = @userId AND IdemKey = @key AND IsDeleted = 0;
                    """, new { tenantId, userId, key });
                if (!CryptographicOperations.FixedTimeEquals(prior.RequestHash, hash))
                    throw new BusinessRuleException("IDEMPOTENCY_KEY_REUSED", "Khóa chống gửi trùng đã dùng cho một yêu cầu khác. Hãy tải lại trang và kiểm tra chứng từ đã tạo.");
                if (prior.StatusCode == 0)
                    throw new ConflictException("Yêu cầu này đang được xử lý. Hãy chờ rồi tải lại trang.", "IDEMPOTENCY_IN_PROGRESS");
                http.Response.StatusCode = prior.StatusCode;
                http.Response.Headers["Idempotent-Replayed"] = "true";
                http.Response.Headers.CacheControl = "no-store";
                if (prior.ResponseJson is not null)
                {
                    http.Response.ContentType = "application/json; charset=utf-8";
                    await http.Response.WriteAsync(prior.ResponseJson, http.RequestAborted);
                }
                return;
            }
        }

        var original = http.Response.Body;
        await using var capture = new MemoryStream();
        http.Response.Body = capture;
        // Release the key only when it is certain nothing was changed: the handler answered with an error, or threw a business / validation
        // error (raised before the change commits). An unexpected failure (cancelled request, database error, 5xx) may come after the commit,
        // so the key stays "in progress" until it expires: a resend is refused (IDEMPOTENCY_IN_PROGRESS) instead of executed a second time.
        var release = false;
        try
        {
            await next(http);
        }
        catch (Exception e) when (e is AppException or BadHttpRequestException)
        {
            http.Response.Body = original;
            await ReleaseAsync(sessions, ctx, recordId);
            throw;
        }
        catch
        {
            http.Response.Body = original;
            throw;
        }
        http.Response.Body = original;

        var status = http.Response.StatusCode;
        var noStore = http.Response.Headers.CacheControl.ToString().Contains("no-store", StringComparison.OrdinalIgnoreCase);
        if (status is >= 200 and < 300 && !noStore)
        {
            string? json = null;
            if (capture.Length is > 0 and <= MaxStoredBytes)
            {
                var text = Encoding.UTF8.GetString(capture.GetBuffer(), 0, (int)capture.Length);
                try { using (JsonDocument.Parse(text)) json = text; } catch (JsonException) { }
            }
            await using var db = sessions.Open(ctx);
            await db.Connection.ExecuteAsync("""
                UPDATE core.IdempotencyRecord SET StatusCode = @status, ResponseJson = @json, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @recordId;
                """, new { status = (short)status, json, userId, recordId });
        }
        else if (status is >= 400 and < 500 || (status is >= 200 and < 300 && noStore)) release = true;
        if (release) await ReleaseAsync(sessions, ctx, recordId);

        capture.Position = 0;
        await capture.CopyToAsync(original, http.RequestAborted);
    }

    private static async Task ReleaseAsync(DbSessionFactory sessions, DataContext ctx, long recordId)
    {
        await using var db = sessions.Open(ctx);
        await db.Connection.ExecuteAsync("DELETE FROM core.IdempotencyRecord WHERE Id = @recordId;", new { recordId });
    }
}

/// <summary>Endpoint marker: this POST creates a numbered document, so an Idempotency-Key is required (06 §1.6, ADR-060).</summary>
internal sealed class IdempotencyKeyRequired
{
    public static readonly IdempotencyKeyRequired Instance = new();
    private IdempotencyKeyRequired() { }
}

internal static class IdempotencyEndpointExtensions
{
    public static TBuilder RequireIdempotencyKey<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
        => builder.WithMetadata(IdempotencyKeyRequired.Instance);
}
