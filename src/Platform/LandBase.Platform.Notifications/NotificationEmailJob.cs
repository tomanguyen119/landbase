using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Platform.Notifications;

/// <summary>
/// Every 5 minutes (ADR-056): e-mails in-app notifications that are committed and not yet mailed, at most 500 per run and only for the
/// last 24 hours (turning mail on later does not flood people with old items). Off unless an SMTP server is configured and
/// Email:SendNotifications is true. Each row is claimed with a conditional UPDATE before it is queued, so several workers never send it twice.
/// Recipients that are inactive, locked or without an address are skipped (marked, not retried).
/// </summary>
public sealed class NotificationEmailJob(IDbSession db, IServiceScopeFactory scopes, IClock clock, IEmailSender sender, IEmailQueue queue, EmailOptions options)
    : IScheduledJob
{
    public const string JobId = "notification-email";

    private sealed record Row(long TenantId, long Id, long UserId, string Title, string? Body);

    public async Task<string> RunAsync(CancellationToken ct)
    {
        if (!sender.IsConfigured || !options.SendNotifications) return "disabled";
        var now = clock.UtcNow;
        var due = (await db.Connection.QueryAsync<Row>("""
            SELECT TOP (500) TenantId, Id, UserId, Title, Body FROM core.Notification
            WHERE EmailedAt IS NULL AND IsDeleted = 0 AND CreatedAt > DATEADD(hour, -24, @now)
            ORDER BY Id;
            """, new { now })).ToList();
        int sent = 0, skipped = 0;
        foreach (var tenant in due.GroupBy(r => r.TenantId))
        {
            ct.ThrowIfCancellationRequested();
            var (s, k) = await SystemScopes.ForTenantAsync(scopes, tenant.Key, $"job:{JobId}:{now:yyyyMMddHHmm}", async sp =>
            {
                var session = sp.GetRequiredService<IDbSession>();
                var emails = await sp.GetRequiredService<IUserDirectory>().GetActiveEmailsAsync(tenant.Select(r => r.UserId).ToList(), ct);
                int a = 0, b = 0;
                foreach (var r in tenant)
                {
                    if (await session.Connection.ExecuteAsync("UPDATE core.Notification SET EmailedAt = @now WHERE Id = @Id AND EmailedAt IS NULL;",
                            new { now, r.Id }) == 0) continue;
                    if (!emails.TryGetValue(r.UserId, out var to)) { b++; continue; }
                    queue.Enqueue(new EmailMessage(to, $"LANDBASE – {r.Title}",
                        $"{r.Title}\n\n{r.Body}\n\nMở LANDBASE để xem chi tiết. Email này được gửi tự động; vui lòng không trả lời.\n"));
                    a++;
                }
                return (a, b);
            });
            sent += s;
            skipped += k;
        }
        return $"sent={sent} skipped={skipped}";
    }
}
