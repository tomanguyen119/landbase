using System.Net;
using System.Net.Mail;
using System.Threading.Channels;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LandBase.Platform.Notifications;

/// <summary>SMTP settings. Host/From from configuration; the password only from the secret store (Email__Password), never from code.</summary>
public sealed class EmailOptions
{
    public const string Section = "Email";
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string? From { get; set; }
    /// <summary>Also e-mail in-app notifications (NotificationEmailJob). Off by default.</summary>
    public bool SendNotifications { get; set; }
}

public sealed class SmtpEmailSender(EmailOptions options) : IEmailSender
{
    public bool IsConfigured => true;

    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        using var client = new SmtpClient(options.Host!, options.Port) { EnableSsl = options.EnableSsl, DeliveryMethod = SmtpDeliveryMethod.Network };
        if (!string.IsNullOrEmpty(options.UserName)) client.Credentials = new NetworkCredential(options.UserName, options.Password);
        using var mail = new MailMessage(options.From!, message.To, message.Subject, message.Body) { BodyEncoding = System.Text.Encoding.UTF8, SubjectEncoding = System.Text.Encoding.UTF8 };
        foreach (var a in message.Attachments ?? [])
            mail.Attachments.Add(new Attachment(new MemoryStream(a.Content), a.FileName, a.ContentType));
        await client.SendMailAsync(mail, ct);
    }
}

/// <summary>No mail server configured: nothing is sent, and the operator is told (without the message content, which may hold a reset link).</summary>
public sealed class DisabledEmailSender(ILogger<DisabledEmailSender> logger) : IEmailSender
{
    public bool IsConfigured => false;

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        logger.LogWarning("E-mail not sent: no SMTP server is configured (Email:Host / Email:From). Subject: {Subject}", message.Subject);
        return Task.CompletedTask;
    }
}

/// <summary>In-memory queue drained by <see cref="EmailDispatcher"/>. Messages are lost on restart; the user can ask again.</summary>
public sealed class EmailQueue : IEmailQueue
{
    private readonly Channel<EmailMessage> channel = Channel.CreateBounded<EmailMessage>(new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropWrite });
    public void Enqueue(EmailMessage message) => channel.Writer.TryWrite(message);
    internal ChannelReader<EmailMessage> Reader => channel.Reader;
}

public sealed class EmailDispatcher(EmailQueue queue, IEmailSender sender, ILogger<EmailDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var m in queue.Reader.ReadAllAsync(stoppingToken))
        {
            try { await sender.SendAsync(m, stoppingToken); }
            catch (Exception e) when (e is not OperationCanceledException) { logger.LogError(e, "E-mail could not be sent. Subject: {Subject}", m.Subject); }
        }
    }
}

public static class EmailServiceCollectionExtensions
{
    public static IServiceCollection AddLandBaseEmail(this IServiceCollection services, EmailOptions options)
    {
        services.AddSingleton(options);
        if (!string.IsNullOrWhiteSpace(options.Host) && !string.IsNullOrWhiteSpace(options.From)) services.AddSingleton<IEmailSender, SmtpEmailSender>();
        else services.AddSingleton<IEmailSender, DisabledEmailSender>();
        services.AddSingleton<EmailQueue>();
        services.AddSingleton<IEmailQueue>(sp => sp.GetRequiredService<EmailQueue>());
        services.AddHostedService<EmailDispatcher>();
        services.AddScheduledJob<NotificationEmailJob>(NotificationEmailJob.JobId, "*/5 * * * *", "Gửi email cho thông báo trong ứng dụng (ADR-056)");
        return services;
    }
}
