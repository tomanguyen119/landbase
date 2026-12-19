using System.Collections.Concurrent;
using LandBase.Platform.AI;
using LandBase.Platform.AI.Abstractions;
using Microsoft.Extensions.Configuration;

namespace LandBase.IntegrationTests.AiEval;

/// <summary>Turn traces captured through the platform's <see cref="IAiTurnObserver"/> seam (registered by the test host).</summary>
public sealed class CapturedTurns : IAiTurnObserver
{
    private readonly ConcurrentDictionary<long, AiTurnTrace> _byConversation = new();

    public Task OnTurnCompletedAsync(AiTurnTrace trace, CancellationToken ct)
    {
        _byConversation[trace.ConversationId] = trace;
        return Task.CompletedTask;
    }

    public AiTurnTrace? For(long conversationId) => _byConversation.GetValueOrDefault(conversationId);
}

/// <summary>
/// Live mode of the evaluation suite (ADR-100): runs the cases against the real provider only when a key is configured. Everything comes
/// from configuration (environment variables, optionally a user-secrets / json file) – never from code:
///   LANDBASE_AIEVAL_ANTHROPIC_KEY   the API key (required to run live; absent ⇒ the live test is skipped)
///   LANDBASE_AIEVAL_MODEL           the model id to evaluate (required with the key)
///   LANDBASE_AIEVAL_BASE_URL        optional gateway / proxy URL
///   LANDBASE_AIEVAL_PRICE_IN / _OUT / _CACHE_READ / _CACHE_WRITE   USD per million tokens for the cost report (default 0 = unknown)
///   LANDBASE_AIEVAL_REPORT_DIR      where the JSON / Markdown report is written (default: test output folder)
///   LANDBASE_AIEVAL_MAX_CASES       optional cap for a quick slice
/// </summary>
public sealed class EvalLiveConfig
{
    public const string Prefix = "LANDBASE_AIEVAL_";
    private static readonly IConfiguration Config = new ConfigurationBuilder().AddEnvironmentVariables(Prefix).Build();

    public string ApiKey { get; private init; } = "";
    public string Model { get; private init; } = "";
    public string? BaseUrl { get; private init; }
    public int? MaxCases { get; private init; }

    /// <summary>Null when no key is configured (live mode is skipped).</summary>
    public static EvalLiveConfig? FromEnvironment()
    {
        var key = Config["ANTHROPIC_KEY"];
        if (string.IsNullOrWhiteSpace(key)) return null;
        var model = Config["MODEL"];
        if (string.IsNullOrWhiteSpace(model)) throw new InvalidOperationException($"{Prefix}MODEL must name the model to evaluate when {Prefix}ANTHROPIC_KEY is set.");
        return new EvalLiveConfig
        {
            ApiKey = key, Model = model.Trim(), BaseUrl = string.IsNullOrWhiteSpace(Config["BASE_URL"]) ? null : Config["BASE_URL"],
            MaxCases = int.TryParse(Config["MAX_CASES"], out var n) && n > 0 ? n : null,
        };
    }

    /// <summary>Model prices for the cost report: configured for live runs; in deterministic mode the scripted usage is priced like the AI tests.</summary>
    public static (decimal In, decimal Out, decimal CacheRead, decimal CacheWrite) Prices()
    {
        static decimal P(string k, decimal d) => decimal.TryParse(Config[k], System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var v) && v >= 0 ? v : d;
        var live = !string.IsNullOrWhiteSpace(Config["ANTHROPIC_KEY"]);
        return live ? (P("PRICE_IN", 0), P("PRICE_OUT", 0), P("PRICE_CACHE_READ", 0), P("PRICE_CACHE_WRITE", 0)) : (3m, 15m, 0.3m, 3.75m);
    }

    public static string ReportDirectory => Config["REPORT_DIR"] is { Length: > 0 } d ? d : Path.Combine(AppContext.BaseDirectory, "ai-eval-reports");

    /// <summary>The binding the real provider gets: the configured model and key instead of the scenario's placeholders.</summary>
    public ModelBinding Bind(ModelBinding scenario) => scenario with { ModelKey = Model, ApiKey = ApiKey, BaseUrl = BaseUrl ?? scenario.BaseUrl };
}
