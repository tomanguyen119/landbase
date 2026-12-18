using System.Collections.Concurrent;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Platform.Notifications;

/// <summary>
/// Real-time notification stream (ADR-071, Server-Sent Events). Non-secret settings, section "Realtime".
/// The stream polls the caller's latest committed notification under the caller's own data context; it never shares rows between users.
/// </summary>
public sealed class RealtimeOptions
{
    public const string Section = "Realtime";

    /// <summary>Off ⇒ GET /me/notifications/stream answers 503 REALTIME_DISABLED and the web bell polls every minute.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>How often the stream looks for new committed notifications of its user.</summary>
    public int PollSeconds { get; set; } = 3;
    /// <summary>A comment line is sent after this much silence so proxies keep the connection open.</summary>
    public int HeartbeatSeconds { get; set; } = 25;
    /// <summary>How often the session (revoked / expired / password changed / user locked) is checked again.</summary>
    public int SessionCheckSeconds { get; set; } = 30;
    /// <summary>Open streams per user (several tabs); one more is refused with 429 REALTIME_STREAM_LIMIT.</summary>
    public int MaxStreamsPerUser { get; set; } = 5;

    public RealtimeOptions Validate()
    {
        if (PollSeconds is < 1 or > 60) throw new InvalidOperationException("Realtime:PollSeconds must be 1..60.");
        if (HeartbeatSeconds is < 1 or > 120) throw new InvalidOperationException("Realtime:HeartbeatSeconds must be 1..120.");
        if (SessionCheckSeconds is < 1 or > 300) throw new InvalidOperationException("Realtime:SessionCheckSeconds must be 1..300.");
        if (MaxStreamsPerUser is < 1 or > 50) throw new InvalidOperationException("Realtime:MaxStreamsPerUser must be 1..50.");
        return this;
    }
}

/// <summary>What one stream event carries – a hint only; the client refetches the list. <c>Unread</c> is the user's unread count.</summary>
public sealed record NotificationEvent(long Id, string Title, string Category, DateTime CreatedAt, int Unread);

public sealed class TooManyStreamsException(int max)
    : AppException("REALTIME_STREAM_LIMIT", $"Bạn đang mở quá nhiều kết nối thông báo (tối đa {max}). Hãy đóng bớt thẻ trình duyệt.", 429);

public sealed class RealtimeDisabledException()
    : AppException("REALTIME_DISABLED", "Thông báo thời gian thực đang tắt; hệ thống tự tải lại thông báo mỗi phút.", 503);

/// <summary>Counts open streams per user in this process (a backplane / shared counter is needed with several API instances).</summary>
public sealed class NotificationStreamLimiter
{
    private readonly ConcurrentDictionary<long, int> _open = new();
    private readonly object _gate = new();

    public int OpenFor(long userId) => _open.TryGetValue(userId, out var n) ? n : 0;

    /// <summary>A lease to dispose when the stream ends, or null when the user already has <paramref name="max"/> streams.</summary>
    public IDisposable? TryAcquire(long userId, int max)
    {
        lock (_gate)
        {
            var n = OpenFor(userId);
            if (n >= max) return null;
            _open[userId] = n + 1;
        }
        return new Lease(this, userId);
    }

    private void Release(long userId)
    {
        lock (_gate)
        {
            var n = OpenFor(userId) - 1;
            if (n <= 0) _open.TryRemove(userId, out _);
            else _open[userId] = n;
        }
    }

    private sealed class Lease(NotificationStreamLimiter owner, long userId) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) owner.Release(userId);
        }
    }
}

/// <summary>
/// Reads the stream user's notifications. Every call opens a short pooled connection carrying the user's own data context (RLS: tenant),
/// filters on the user id from that context, and reads with READ COMMITTED – a row of a transaction that has not committed is never seen,
/// so nothing that may still roll back is announced. No connection is held between polls.
/// </summary>
public sealed class NotificationFeed(DbSessionFactory sessions)
{
    public async Task<long> LatestIdAsync(DataContext ctx, CancellationToken ct)
    {
        await using var db = sessions.Open(ctx);
        return await db.Connection.ExecuteScalarAsync<long>(new CommandDefinition(
            "SELECT ISNULL(MAX(Id), 0) FROM core.Notification WHERE UserId = @UserId AND IsDeleted = 0;",
            new { UserId = RequireUser(ctx) }, cancellationToken: ct));
    }

    /// <summary>Notifications of the context's user with an id above <paramref name="afterId"/>, oldest first, plus the unread count.</summary>
    public async Task<IReadOnlyList<NotificationEvent>> SinceAsync(DataContext ctx, long afterId, int take, CancellationToken ct)
    {
        var userId = RequireUser(ctx);
        await using var db = sessions.Open(ctx);
        var rows = (await db.Connection.QueryAsync<(long Id, string Title, string Category, DateTime CreatedAt)>(new CommandDefinition("""
            SELECT TOP (@take) Id, Title, Category, CreatedAt FROM core.Notification
            WHERE UserId = @userId AND IsDeleted = 0 AND Id > @afterId
            ORDER BY Id;
            """, new { take = Math.Clamp(take, 1, 100), userId, afterId }, cancellationToken: ct))).ToList();
        if (rows.Count == 0) return [];
        var unread = await db.Connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM core.Notification WHERE UserId = @userId AND IsDeleted = 0 AND ReadAt IS NULL;", new { userId }, cancellationToken: ct));
        return rows.Select(r => new NotificationEvent(r.Id, r.Title, r.Category, r.CreatedAt, unread)).ToList();
    }

    private static long RequireUser(DataContext ctx) =>
        ctx is { TenantId: not null, UserId: { } u, IsSystem: false } ? u : throw new InvalidOperationException("The notification stream needs a user data context.");
}

public static class RealtimeServiceCollectionExtensions
{
    public static IServiceCollection AddLandBaseRealtime(this IServiceCollection services, RealtimeOptions options)
    {
        services.AddSingleton(options.Validate());
        services.AddSingleton<NotificationStreamLimiter>();
        services.AddSingleton<NotificationFeed>();
        return services;
    }
}
