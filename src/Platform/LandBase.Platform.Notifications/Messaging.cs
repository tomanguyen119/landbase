using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LandBase.Platform.Notifications;

/// <summary>
/// SMS and Zalo OA settings (ADR-064). Only the non-secret parts belong in appsettings; ApiKey / SecretKey / tokens come from the secret store
/// (environment variables such as Messaging__Sms__ApiKey, Messaging__Zalo__SecretKey). Empty provider = channel off.
/// </summary>
public sealed class MessagingOptions
{
    public const string Section = "Messaging";
    public SmsOptions Sms { get; set; } = new();
    public ZaloOptions Zalo { get; set; } = new();
    public int TimeoutSeconds { get; set; } = 15;
}

public sealed class SmsOptions
{
    /// <summary>ESMS (esms.vn), SPEEDSMS (speedsms.vn) or HTTP (any gateway taking {to, text} with a Bearer key). Empty = off.</summary>
    public string? Provider { get; set; }
    public string? ApiKey { get; set; }
    public string? SecretKey { get; set; }
    /// <summary>Registered brand name (sender).</summary>
    public string? BrandName { get; set; }
    /// <summary>Provider's message type code: eSMS "2" = brand-name customer care; SpeedSMS 5 = brand name.</summary>
    public string? SmsType { get; set; }
    /// <summary>Overrides the provider's endpoint (HTTP provider: required).</summary>
    public string? BaseUrl { get; set; }

    public bool IsConfigured => (Provider ?? "").Trim().ToUpperInvariant() switch
    {
        "ESMS" => Has(ApiKey) && Has(SecretKey) && Has(BrandName),
        "SPEEDSMS" => Has(ApiKey) && Has(BrandName),
        "HTTP" => Has(ApiKey) && Has(BaseUrl),
        _ => false,
    };

    internal static bool Has(string? v) => !string.IsNullOrWhiteSpace(v);
}

/// <summary>Zalo Notification Service (ZNS) through the developer's Official Account.</summary>
public sealed class ZaloOptions
{
    public string? AppId { get; set; }
    public string? SecretKey { get; set; }
    /// <summary>First refresh token from the OA authorisation; after the first refresh the rotated token is kept encrypted in core.IntegrationToken.</summary>
    public string? RefreshToken { get; set; }
    /// <summary>Optional fixed access token (testing); refresh is preferred because access tokens expire after about 25 hours.</summary>
    public string? AccessToken { get; set; }
    public string ApiUrl { get; set; } = "https://business.openapi.zalo.me/message/template";
    public string OAuthUrl { get; set; } = "https://oauth.zaloapp.com/v4/oa/access_token";

    public bool IsConfigured => (SmsOptions.Has(AppId) && SmsOptions.Has(SecretKey) && SmsOptions.Has(RefreshToken)) || SmsOptions.Has(AccessToken);
}

/// <summary>The HTTP client used for providers (one per process; tests replace the handler).</summary>
public sealed class MessagingHttp(HttpClient client)
{
    public HttpClient Client { get; } = client;
}

internal interface ISmsProvider
{
    Task<MessageResult> SendAsync(string e164, string text, CancellationToken ct);
}

/// <summary>eSMS.vn REST v4 (SendMultipleMessage_V4_post_json): CodeResult "100" = accepted.</summary>
internal sealed class EsmsProvider(SmsOptions o, HttpClient http) : ISmsProvider
{
    public async Task<MessageResult> SendAsync(string e164, string text, CancellationToken ct)
    {
        var url = o.BaseUrl ?? "https://rest.esms.vn/MainService.svc/json/SendMultipleMessage_V4_post_json/";
        using var res = await http.PostAsJsonAsync(url, new
        {
            ApiKey = o.ApiKey, SecretKey = o.SecretKey, Phone = Messaging.LocalNumber(e164), Content = text, Brandname = o.BrandName,
            SmsType = o.SmsType ?? "2", IsUnicode = Messaging.IsAscii(text) ? "0" : "1",
        }, Messaging.Exact, ct);
        var body = await Messaging.ReadJsonAsync(res, ct);
        var code = body?["CodeResult"]?.ToString();
        return code == "100" ? new MessageResult(true, body?["SMSID"]?.ToString(), null)
            : new MessageResult(false, null, $"eSMS {code ?? ((int)res.StatusCode).ToString()}: {body?["ErrorMessage"]}");
    }
}

/// <summary>SpeedSMS.vn (/index.php/sms/send, Basic auth with the access token): status "success" = accepted.</summary>
internal sealed class SpeedSmsProvider(SmsOptions o, HttpClient http) : ISmsProvider
{
    public async Task<MessageResult> SendAsync(string e164, string text, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, o.BaseUrl ?? "https://api.speedsms.vn/index.php/sms/send");
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{o.ApiKey}:x")));
        req.Content = JsonContent.Create(new { to = new[] { e164.TrimStart('+') }, content = text, sms_type = int.TryParse(o.SmsType, out var t) ? t : 5, sender = o.BrandName }, options: Messaging.Exact);
        using var res = await http.SendAsync(req, ct);
        var body = await Messaging.ReadJsonAsync(res, ct);
        return body?["status"]?.ToString() == "success" ? new MessageResult(true, body?["data"]?["tranId"]?.ToString(), null)
            : new MessageResult(false, null, $"SpeedSMS {body?["code"] ?? ((int)res.StatusCode).ToString()}: {body?["message"]}");
    }
}

/// <summary>Any gateway: POST {to, text, sender} with "Authorization: Bearer ApiKey"; 2xx = accepted, "id" read when present.</summary>
internal sealed class HttpSmsProvider(SmsOptions o, HttpClient http) : ISmsProvider
{
    public async Task<MessageResult> SendAsync(string e164, string text, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, o.BaseUrl);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.ApiKey);
        req.Content = JsonContent.Create(new { to = e164, text, sender = o.BrandName }, options: Messaging.Exact);
        using var res = await http.SendAsync(req, ct);
        var body = await Messaging.ReadJsonAsync(res, ct);
        return res.IsSuccessStatusCode ? new MessageResult(true, body?["id"]?.ToString(), null) : new MessageResult(false, null, $"HTTP {(int)res.StatusCode}");
    }
}

/// <summary>
/// Zalo OA access token: refreshed with the refresh token (single use – Zalo returns a new one each time), both kept encrypted in
/// core.IntegrationToken so a restart continues with the latest. One refresh at a time per process.
/// </summary>
public sealed class ZaloTokenStore(MessagingOptions options, MessagingHttp http, DbSessionFactory sessions, IServiceProvider services, IClock clock,
    ILogger<ZaloTokenStore> logger)
{
    private const string Provider = "ZALO_OA";
    private const string Purpose = "core.integration.zalo";
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<string?> AccessTokenAsync(bool forceRefresh, CancellationToken ct)
    {
        var z = options.Zalo;
        var protector = services.GetService<IPiiProtector>();
        if (protector is null || !(SmsOptions.Has(z.AppId) && SmsOptions.Has(z.SecretKey) && SmsOptions.Has(z.RefreshToken))) return z.AccessToken;
        await _gate.WaitAsync(ct);
        try
        {
            await using var db = sessions.Open(new DataContext { CorrelationId = "zalo-token" });
            var row = await db.Connection.QueryFirstOrDefaultAsync<(byte[]? AccessTokenEnc, byte[]? RefreshTokenEnc, DateTime? AccessExpiresAt)>(
                "SELECT AccessTokenEnc, RefreshTokenEnc, AccessExpiresAt FROM core.IntegrationToken WHERE Provider = @Provider;", new { Provider });
            if (!forceRefresh && row.AccessTokenEnc is { } a && row.AccessExpiresAt > clock.UtcNow.AddMinutes(5)) return protector.Decrypt(a, Purpose);
            var refresh = row.RefreshTokenEnc is { } r ? protector.Decrypt(r, Purpose) : z.RefreshToken!;
            using var req = new HttpRequestMessage(HttpMethod.Post, z.OAuthUrl)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                    { ["refresh_token"] = refresh, ["app_id"] = z.AppId!, ["grant_type"] = "refresh_token" }),
            };
            req.Headers.Add("secret_key", z.SecretKey);
            using var res = await http.Client.SendAsync(req, ct);
            var body = await Messaging.ReadJsonAsync(res, ct);
            var access = body?["access_token"]?.ToString();
            var next = body?["refresh_token"]?.ToString();
            if (string.IsNullOrEmpty(access) || string.IsNullOrEmpty(next))
            {
                logger.LogWarning("Zalo OA token refresh refused: {Error}", body?["error_name"] ?? body?["error"] ?? (int)res.StatusCode);
                return null;
            }
            var seconds = int.TryParse(body?["expires_in"]?.ToString(), out var s) ? s : 3600;
            var p = new { Provider, A = protector.Encrypt(access, Purpose), R = protector.Encrypt(next, Purpose), E = clock.UtcNow.AddSeconds(seconds), Now = clock.UtcNow };
            await db.Connection.ExecuteAsync("""
                UPDATE core.IntegrationToken SET AccessTokenEnc = @A, RefreshTokenEnc = @R, AccessExpiresAt = @E, UpdatedAt = @Now WHERE Provider = @Provider;
                IF @@ROWCOUNT = 0 INSERT core.IntegrationToken (Provider, AccessTokenEnc, RefreshTokenEnc, AccessExpiresAt, UpdatedAt) VALUES (@Provider, @A, @R, @E, @Now);
                """, p);
            return access;
        }
        finally { _gate.Release(); }
    }
}

/// <summary>Zalo ZNS template message: error 0 = accepted; an invalid / expired token (-124) is refreshed once and retried.</summary>
internal sealed class ZaloZnsProvider(ZaloOptions o, HttpClient http, ZaloTokenStore tokens)
{
    public async Task<MessageResult> SendAsync(string e164, string templateId, IReadOnlyDictionary<string, string> data, string trackingId, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var token = await tokens.AccessTokenAsync(attempt > 0, ct);
            if (string.IsNullOrEmpty(token)) return new MessageResult(false, null, "Zalo OA: không lấy được access token (kiểm tra AppId / SecretKey / RefreshToken).");
            using var req = new HttpRequestMessage(HttpMethod.Post, o.ApiUrl)
            {
                Content = JsonContent.Create(new { phone = e164.TrimStart('+'), template_id = templateId, template_data = data, tracking_id = trackingId }, options: Messaging.Exact),
            };
            req.Headers.Add("access_token", token);
            using var res = await http.SendAsync(req, ct);
            var body = await Messaging.ReadJsonAsync(res, ct);
            var error = body?["error"]?.ToString();
            if (error == "0") return new MessageResult(true, body?["data"]?["msg_id"]?.ToString(), null);
            if (error == "-124" && attempt == 0) continue;
            return new MessageResult(false, null, $"Zalo {error ?? ((int)res.StatusCode).ToString()}: {body?["message"]}");
        }
        return new MessageResult(false, null, "Zalo: token không hợp lệ.");
    }
}

/// <summary>Sends through the configured provider and logs every attempt (core.MessageLog: masked phone, template, outcome – never the content).</summary>
public sealed class MessageGateway(MessagingOptions options, MessagingHttp http, ZaloTokenStore tokens, IDbSession db, IDataContextAccessor ctx,
    ILogger<MessageGateway> logger) : IMessageGateway
{
    public IReadOnlyList<ChannelStatus> Channels() =>
    [
        new(MessageChannels.Sms, options.Sms.IsConfigured, options.Sms.IsConfigured ? options.Sms.Provider!.Trim().ToUpperInvariant() : null),
        new(MessageChannels.Zalo, options.Zalo.IsConfigured, options.Zalo.IsConfigured ? "ZALO_ZNS" : null),
    ];

    public async Task<MessageResult> SendAsync(OutboundMessage m, CancellationToken ct = default)
    {
        var channel = (m.Channel ?? "").Trim().ToUpperInvariant();
        if (channel is not (MessageChannels.Sms or MessageChannels.Zalo)) throw ValidationException.For("channel", "Kênh SMS hoặc ZALO.");
        var e164 = Pii.NormalizePhone(m.Phone);
        if (e164 is null || !e164.StartsWith("+84", StringComparison.Ordinal)) throw ValidationException.For("phone", "Số điện thoại Việt Nam không hợp lệ.");
        MessageResult result;
        if (channel == MessageChannels.Sms)
        {
            if (string.IsNullOrWhiteSpace(m.Text) || m.Text.Length > 612) throw ValidationException.For("text", "Nội dung 1–612 ký tự.");
            result = !options.Sms.IsConfigured ? new MessageResult(false, null, "Chưa kết nối SMS (thiếu cấu hình Messaging:Sms).")
                : await TryAsync(() => SmsProvider().SendAsync(e164, m.Text, ct));
        }
        else
        {
            if (string.IsNullOrWhiteSpace(m.TemplateId)) throw ValidationException.For("templateId", "Zalo ZNS cần mã mẫu đã được duyệt.");
            var trackingId = Guid.NewGuid().ToString("N");
            result = !options.Zalo.IsConfigured ? new MessageResult(false, null, "Chưa kết nối Zalo OA (thiếu cấu hình Messaging:Zalo).")
                : await TryAsync(() => new ZaloZnsProvider(options.Zalo, http.Client, tokens)
                    .SendAsync(e164, m.TemplateId.Trim(), m.TemplateData ?? new Dictionary<string, string>(), trackingId, ct));
        }
        var c = ctx.Current;
        if (c.TenantId is { } tenantId)
            await db.Connection.ExecuteAsync("""
                INSERT core.MessageLog (TenantId, Channel, PhoneMasked, TemplateCode, Status, ProviderMessageId, Error, SourceType, SourceId, SentBy)
                VALUES (@tenantId, @channel, @masked, @template, @status, @id, @error, @SourceType, @SourceId, @UserId);
                """, new
                {
                    tenantId, channel, masked = Pii.MaskPhone(e164), template = channel == MessageChannels.Zalo ? m.TemplateId!.Trim() : null,
                    status = result.Sent ? "SENT" : "FAILED", id = Cut(result.ProviderMessageId, 100), error = Cut(result.Error, 500), m.SourceType, m.SourceId,
                    c.UserId,
                }, db.Transaction);
        return result;
    }

    private ISmsProvider SmsProvider() => options.Sms.Provider!.Trim().ToUpperInvariant() switch
    {
        "ESMS" => new EsmsProvider(options.Sms, http.Client),
        "SPEEDSMS" => new SpeedSmsProvider(options.Sms, http.Client),
        _ => new HttpSmsProvider(options.Sms, http.Client),
    };

    private async Task<MessageResult> TryAsync(Func<Task<MessageResult>> send)
    {
        try { return await send(); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(e, "Message provider call failed");
            return new MessageResult(false, null, "Không kết nối được nhà cung cấp: " + e.GetType().Name);
        }
    }

    private static string? Cut(string? s, int n) => s is null ? null : s.Length > n ? s[..n] : s;
}

public static class Messaging
{
    /// <summary>Property names exactly as written (providers' field names are case-sensitive), Vietnamese text not escaped.</summary>
    internal static readonly JsonSerializerOptions Exact = new()
    {
        PropertyNamingPolicy = null, DictionaryKeyPolicy = null, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    internal static string LocalNumber(string e164) => "0" + e164[3..];
    internal static bool IsAscii(string s) => s.All(ch => ch < 128);

    internal static async Task<JsonNode?> ReadJsonAsync(HttpResponseMessage res, CancellationToken ct)
    {
        var text = await res.Content.ReadAsStringAsync(ct);
        try { return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text); }
        catch (JsonException) { return null; }
    }

    public static IServiceCollection AddLandBaseMessaging(this IServiceCollection services, MessagingOptions options)
    {
        services.AddSingleton(options);
        services.AddSingleton(new MessagingHttp(new HttpClient { Timeout = TimeSpan.FromSeconds(Math.Clamp(options.TimeoutSeconds, 3, 120)) }));
        services.AddSingleton<ZaloTokenStore>();
        services.AddScoped<IMessageGateway, MessageGateway>();
        return services;
    }
}
