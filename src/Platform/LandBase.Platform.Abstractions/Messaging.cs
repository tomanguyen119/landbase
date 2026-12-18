namespace LandBase.Platform.Abstractions;

/// <summary>Outbound SMS / Zalo OA (ADR-064). Providers and keys come only from configuration / the secret store, never from code.</summary>
public static class MessageChannels
{
    public const string Sms = "SMS";
    public const string Zalo = "ZALO";
}

/// <summary>
/// SMS: <see cref="Text"/> (brand-name SMS content must match a template registered with the carriers). Zalo ZNS: an approved
/// <see cref="TemplateId"/> with <see cref="TemplateData"/>. The phone is any Vietnamese number format; it is normalised before sending.
/// </summary>
public sealed record OutboundMessage(string Channel, string Phone, string? Text = null, string? TemplateId = null,
    IReadOnlyDictionary<string, string>? TemplateData = null, string? SourceType = null, long? SourceId = null);

public sealed record MessageResult(bool Sent, string? ProviderMessageId, string? Error);

/// <summary>Whether a channel is connected (keys present) – never the keys themselves.</summary>
public sealed record ChannelStatus(string Channel, bool Configured, string? Provider);

public interface IMessageGateway
{
    IReadOnlyList<ChannelStatus> Channels();

    /// <summary>
    /// Sends one message and writes core.MessageLog for the current tenant (masked phone, no content). A refusal by the provider or a channel that
    /// is not configured returns <c>Sent = false</c> with the reason; it does not throw. An invalid phone number is a validation error.
    /// </summary>
    Task<MessageResult> SendAsync(OutboundMessage message, CancellationToken ct = default);
}
