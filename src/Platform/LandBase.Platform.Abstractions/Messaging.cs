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

/// <summary>Scheduled customer messages (ADR-066). Each module that owns the data registers a runner for its code.</summary>
public static class AutomationCodes
{
    public const string Birthday = "BIRTHDAY";
    public const string PaymentDue = "PAYMENT_DUE";
    public const string HandoverAppointment = "HANDOVER_APPOINTMENT";
    public static readonly IReadOnlyList<string> All = [Birthday, PaymentDue, HandoverAppointment];
}

/// <summary>What a runner needs from the tenant's automation settings. <see cref="TargetDate"/> = business today + DaysBefore.</summary>
public sealed record AutomationSettings(string Code, string Channel, int DaysBefore, string? SmsText, string? TemplateId, DateOnly TargetDate);

public sealed record AutomationRunResult(int Sent, int Failed, int Skipped);

/// <summary>Finds today's recipients for one automation code and sends through <see cref="IAutomationSender"/>. Never changes business state.</summary>
public interface IMessageAutomationRunner
{
    string Code { get; }
    Task<AutomationRunResult> RunAsync(AutomationSettings settings, CancellationToken ct = default);
}

public enum AutomationOutcome { Sent, Failed, Skipped, AlreadyDone }

/// <summary>
/// Sends one automated message: claims <c>(code, targetKey)</c> first so a target never gets the same message twice (several runs, several
/// API instances), fills <c>{key}</c> placeholders of the SMS text from <paramref name="data"/>, or passes <paramref name="data"/> as ZNS template data.
/// </summary>
public interface IAutomationSender
{
    Task<AutomationOutcome> SendAsync(AutomationSettings settings, string targetKey, string? phone, IReadOnlyDictionary<string, string> data,
        string sourceType, long sourceId, string? skipReason = null, CancellationToken ct = default);
}
