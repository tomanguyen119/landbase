using System.Text;
using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Identity;
using LandBase.Platform.Notifications;
using LandBase.SharedKernel;
using Microsoft.AspNetCore.Http.Features;

namespace LandBase.Api;

/// <summary>
/// GET /api/v1/me/notifications/stream – Server-Sent Events for the notification bell (ADR-071).
/// Authenticated like every other route (Authorization header; the token is never accepted in the query string). The stream:
/// - every Realtime:PollSeconds reads the caller's notifications above the last id it announced, through <see cref="NotificationFeed"/>
///   (short connection, caller's own data context, committed rows only) and sends one "notification" event per row with
///   {id, title, category, createdAt, unread} – never the body; the client refetches the list;
/// - sends a ": ping" comment after Realtime:HeartbeatSeconds of silence;
/// - re-validates the session every Realtime:SessionCheckSeconds and ends with "event: end" (SESSION_ENDED) when it was revoked / expired /
///   the password changed / the user was locked, and with TOKEN_EXPIRED when the access token expires (the client refreshes and reconnects);
/// - at most Realtime:MaxStreamsPerUser streams per user in this process (429 REALTIME_STREAM_LIMIT).
/// One API instance only: with several instances each stream still works (it polls the database), but the per-user limit is per instance.
/// </summary>
internal static class NotificationStreamEndpoint
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const int BatchSize = 20;

    public static void Map(RouteGroupBuilder group) => group.MapGet("/stream", StreamAsync);

    private static async Task StreamAsync(HttpContext http, IDataContextAccessor dataContext, NotificationFeed feed, NotificationStreamLimiter limiter,
        RealtimeOptions options, AuthService auth, IClock clock, IHostApplicationLifetime lifetime)
    {
        if (!options.Enabled) throw new RealtimeDisabledException();
        var claims = Claims(http) ?? throw new UnauthorizedException();
        var ctx = dataContext.Current;
        if (ctx.UserId != claims.UserId || ctx.TenantId != claims.TenantId) throw new UnauthorizedException();

        using var lease = limiter.TryAcquire(claims.UserId, options.MaxStreamsPerUser) ?? throw new TooManyStreamsException(options.MaxStreamsPerUser);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, lifetime.ApplicationStopping);
        var ct = cts.Token;
        // Only rows created after the stream opened are announced; what existed before is in the list the client already loaded.
        var last = await feed.LatestIdAsync(ctx, ct);

        var res = http.Response;
        res.StatusCode = StatusCodes.Status200OK;
        res.ContentType = "text/event-stream; charset=utf-8";
        res.Headers.CacheControl = "no-cache, no-store, no-transform";
        res.Headers["X-Accel-Buffering"] = "no"; // reverse proxies (nginx) must not buffer the stream
        http.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        var poll = TimeSpan.FromSeconds(options.PollSeconds);
        var heartbeat = TimeSpan.FromSeconds(options.HeartbeatSeconds);
        var sessionCheck = TimeSpan.FromSeconds(options.SessionCheckSeconds);
        var lastWrite = clock.UtcNow;
        var lastSessionCheck = clock.UtcNow;
        try
        {
            await WriteAsync(res, ": connected\n\n", ct);
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(poll, ct);
                var now = clock.UtcNow;
                if (claims.ExpiresAt is { } exp && now >= exp)
                {
                    await EndAsync(res, "TOKEN_EXPIRED", ct);
                    return;
                }
                if (now - lastSessionCheck >= sessionCheck)
                {
                    lastSessionCheck = now;
                    if (await auth.ValidateSessionAsync(claims.TenantId, claims.UserId, claims.SessionId, claims.Stamp, ct) is null)
                    {
                        await EndAsync(res, "SESSION_ENDED", ct);
                        return;
                    }
                }

                var events = await feed.SinceAsync(ctx, last, BatchSize, ct);
                if (events.Count > 0)
                {
                    var sb = new StringBuilder();
                    foreach (var e in events)
                    {
                        sb.Append("id: ").Append(e.Id).Append("\nevent: notification\ndata: ").Append(JsonSerializer.Serialize(e, Json)).Append("\n\n");
                        last = Math.Max(last, e.Id);
                    }
                    await WriteAsync(res, sb.ToString(), ct);
                    lastWrite = now;
                }
                else if (now - lastWrite >= heartbeat)
                {
                    await WriteAsync(res, ": ping\n\n", ct);
                    lastWrite = now;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // client went away or the server is stopping
        }
        catch (IOException)
        {
            // connection reset while writing
        }
    }

    private static async Task WriteAsync(HttpResponse res, string text, CancellationToken ct)
    {
        await res.WriteAsync(text, Encoding.UTF8, ct);
        await res.Body.FlushAsync(ct);
    }

    private static Task EndAsync(HttpResponse res, string reason, CancellationToken ct) =>
        WriteAsync(res, $"event: end\ndata: {JsonSerializer.Serialize(new { reason }, Json)}\n\n", ct);

    private sealed record StreamClaims(long TenantId, long UserId, long SessionId, Guid Stamp, DateTime? ExpiresAt);

    private static StreamClaims? Claims(HttpContext http)
    {
        static long? L(string? v) => long.TryParse(v, out var x) ? x : null;
        var u = http.User;
        var tenantId = L(u.FindFirst(LandBaseClaims.TenantId)?.Value);
        var userId = L(u.FindFirst(LandBaseClaims.UserId)?.Value);
        var sessionId = L(u.FindFirst(LandBaseClaims.SessionId)?.Value);
        if (tenantId is null || userId is null || sessionId is null || !Guid.TryParse(u.FindFirst(LandBaseClaims.SecurityStamp)?.Value, out var stamp))
            return null;
        DateTime? exp = L(u.FindFirst("exp")?.Value) is { } s ? DateTimeOffset.FromUnixTimeSeconds(s).UtcDateTime : null;
        return new StreamClaims(tenantId.Value, userId.Value, sessionId.Value, stamp, exp);
    }
}
