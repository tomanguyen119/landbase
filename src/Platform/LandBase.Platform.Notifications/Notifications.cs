using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Platform.Notifications;

public sealed record NotificationDto(long Id, string Category, string Title, string? Body, string? EntityType, long? EntityId, DateTime CreatedAt,
    DateTime? ReadAt);

/// <summary>
/// In-app notifications (01 §3 Platform.Notifications, first slice): rows written in the business transaction, read by the recipient only.
/// Real-time push (SignalR), e-mail and SMS/Zalo adapters come later and will read the same rows via the outbox.
/// </summary>
public sealed class NotificationSink(IDbSession db, IDataContextAccessor ctx) : RepositoryBase(db), INotificationSink
{
    public async Task NotifyAsync(IEnumerable<long> userIds, string category, string title, string? body, string? entityType, long? entityId,
        CancellationToken ct = default)
    {
        var c = ctx.Current;
        if (c.TenantId is null) throw new InvalidOperationException("Notifications need a tenant in the data context.");
        foreach (var userId in userIds.Distinct())
            await ExecAsync("""
                INSERT core.Notification (TenantId, UserId, Category, Title, Body, EntityType, EntityId, CreatedBy)
                VALUES (@TenantId, @RecipientId, @category, @Title, @Body, @entityType, @entityId, @UserId);
                """, new { c.TenantId, RecipientId = userId, category, Title = Truncate(title, 300), Body = body is null ? null : Truncate(body, 2000), entityType,
                           entityId, c.UserId });
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}

public sealed class NotificationInbox(IDbSession db, ICurrentUser me) : RepositoryBase(db)
{
    public async Task<(IReadOnlyList<NotificationDto> Items, int Unread)> ListAsync(bool unreadOnly, int take)
    {
        take = Math.Clamp(take, 1, 200);
        var items = (await QueryAsync<NotificationDto>("""
            SELECT TOP (@take) Id, Category, Title, Body, EntityType, EntityId, CreatedAt, ReadAt FROM core.Notification
            WHERE UserId = @UserId AND IsDeleted = 0 AND (@unreadOnly = 0 OR ReadAt IS NULL)
            ORDER BY Id DESC;
            """, new { take, me.UserId, unreadOnly })).ToList();
        var unread = await ScalarAsync<int>("SELECT COUNT(*) FROM core.Notification WHERE UserId = @UserId AND IsDeleted = 0 AND ReadAt IS NULL",
            new { me.UserId });
        return (items, unread);
    }

    public async Task MarkReadAsync(long id)
    {
        if (await ExecAsync("""
                UPDATE core.Notification SET ReadAt = ISNULL(ReadAt, SYSUTCDATETIME()), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND UserId = @UserId AND IsDeleted = 0;
                """, new { id, me.UserId }) == 0)
            throw new NotFoundException("Thông báo", id);
    }

    public Task<int> MarkAllReadAsync() =>
        ExecAsync("""
            UPDATE core.Notification SET ReadAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE UserId = @UserId AND IsDeleted = 0 AND ReadAt IS NULL;
            """, new { me.UserId });
}

public static class NotificationServiceCollectionExtensions
{
    public static IServiceCollection AddLandBaseNotifications(this IServiceCollection services)
    {
        services.AddScoped<INotificationSink, NotificationSink>();
        services.AddScoped<NotificationInbox>();
        return services;
    }
}
