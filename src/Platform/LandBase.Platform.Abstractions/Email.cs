namespace LandBase.Platform.Abstractions;

/// <summary>One plain-text e-mail. Never carries secrets other than one-time links the recipient asked for.</summary>
public sealed record EmailMessage(string To, string Subject, string Body);

/// <summary>Delivers e-mail (SMTP adapter, or a disabled sender when no server is configured).</summary>
public interface IEmailSender
{
    bool IsConfigured { get; }
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}

/// <summary>
/// Hands e-mail to a background sender so the caller's response time does not reveal whether a message was sent
/// (password reset must not tell an attacker which accounts exist).
/// </summary>
public interface IEmailQueue
{
    void Enqueue(EmailMessage message);
}
