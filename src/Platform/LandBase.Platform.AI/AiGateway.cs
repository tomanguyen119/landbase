using System.Diagnostics;
using LandBase.Platform.Abstractions;
using LandBase.Platform.AI.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.Logging;

namespace LandBase.Platform.AI;

/// <summary>API keys by secret name, from the host's secret store (configuration section "AiSecrets", e.g. env AiSecrets__anthropic_main).
/// The database only holds the name (ai.Provider.ApiKeySecretName).</summary>
public sealed class AiSecrets(IReadOnlyDictionary<string, string> values)
{
    private readonly Dictionary<string, string> _values = values.Where(kv => !string.IsNullOrWhiteSpace(kv.Value))
        .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

    public string? Get(string name) => _values.GetValueOrDefault(name);
}

/// <summary>An approved ai.DataPolicy for one data class.</summary>
public sealed record ApprovedDataPolicy(long Id, DataClass DataClass, IReadOnlySet<string> AllowedResidency, string PiiHandling, string ContentLogging,
    int ConversationRetentionDays);

/// <summary>One usable model of a profile, in try order (primary first, then the fallbacks).</summary>
public sealed record ModelCandidate(int SeqNo, ModelBinding Binding, string DataResidency, IReadOnlySet<string> OnConditions, decimal InputCostPerMTok,
    decimal OutputCostPerMTok, decimal CacheReadCostPerMTok, decimal CacheWriteCostPerMTok, string BillingCurrency, int MaxOutputTokens);

/// <summary>
/// What a feature may use for this request: the profile, its candidates and the approved data policies. Built once per request by
/// <see cref="AiGateway.OpenAsync"/>; every model round of the request goes through <see cref="AiGateway.CompleteAsync"/>.
/// </summary>
public sealed record AiSession(string ProfileCode, string? Effort, int MaxOutputTokens, TimeSpan Timeout, DataClass ProfileMaxDataClass,
    IReadOnlyList<ModelCandidate> Candidates, IReadOnlyDictionary<DataClass, ApprovedDataPolicy> Policies)
{
    /// <summary>Highest data class that may be sent: within the profile's limit, with an approved policy whose residency some candidate meets.</summary>
    public DataClass? MaxSendableClass =>
        Enum.GetValues<DataClass>().Where(c => c <= ProfileMaxDataClass && CandidatesFor(c).Count > 0).Select(c => (DataClass?)c).DefaultIfEmpty(null).Max();

    public ApprovedDataPolicy? PolicyFor(DataClass c) => Policies.GetValueOrDefault(c);

    public IReadOnlyList<ModelCandidate> CandidatesFor(DataClass c) =>
        c > ProfileMaxDataClass || PolicyFor(c) is not { } p ? [] : Candidates.Where(m => p.AllowedResidency.Contains(m.DataResidency)).ToList();
}

/// <param name="AgentCode">ADR-099: the agent the call is made for (usage and cost by agent); GENERAL for the general assistant.</param>
public sealed record GatewayCall(AiSession Session, DataClass DataClass, LlmCall Call, long? UserId, long? LegalEntityId, long? ConversationId,
    string? AgentCode = null);

public sealed record GatewayResult(LlmResult Result, string ProviderCode, string ModelKey, bool FallbackUsed);

/// <summary>
/// The only way to a model (09 §3, ADR-012). Order of checks, each failing closed:
///  1. AI enabled for the tenant (kill switch, default off) – AI_DISABLED;
///  2. the feature's model profile exists and is active – AI_PROFILE_NOT_CONFIGURED;
///  3. an APPROVED data policy for the data class being sent, within the profile's limit, and a candidate model whose provider's data
///     residency the policy allows and whose API key is present – AI_DATA_POLICY_NOT_CONFIGURED / AI_DATA_CLASS_NOT_ALLOWED / AI_NO_ALLOWED_MODEL;
///  4. a monthly budget for the tenant with room for the estimate (reserved atomically, settled with the real cost) –
///     AI_BUDGET_NOT_CONFIGURED / AI_BUDGET_EXCEEDED;
///  5. the call, then the profile's fallbacks on the configured conditions (TRANSIENT, RATE_LIMIT, REFUSAL) – AI_PROVIDER_UNAVAILABLE /
///     AI_PROVIDER_ERROR. Every attempt is written to ai.UsageLog.
/// The gateway never retries a request on another model for an error that is the request's own fault (invalid request, auth).
/// </summary>
public sealed class AiGateway(IDbSession db, IEnumerable<ILlmProvider> providers, AiSecrets secrets, AiStore store,
    IClock clock, ILogger<AiGateway> logger) : RepositoryBase(db)
{
    private readonly Dictionary<string, ILlmProvider> _providers = providers.GroupBy(p => p.ProviderCode)
        .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);

    public async Task EnsureEnabledAsync()
    {
        var s = await FirstAsync<SettingRow>("SELECT AiEnabled, DisabledReason FROM ai.Setting WHERE IsDeleted = 0;");
        if (s is not { AiEnabled: true })
            throw new BusinessRuleException("AI_DISABLED", "Trợ lý AI đang tắt cho doanh nghiệp này" +
                (string.IsNullOrWhiteSpace(s?.DisabledReason) ? "." : $": {s.DisabledReason}.") + " Hệ thống vẫn hoạt động bình thường không cần AI.");
    }

    public async Task<AiSession> OpenAsync(string profileCode)
    {
        await EnsureEnabledAsync();
        var profile = await FirstAsync<ProfileRow>("""
            SELECT Id, ProfileCode, PrimaryModelId, Effort, MaxOutputTokens, TimeoutSeconds, MaxDataClass
            FROM ai.ModelProfile WHERE ProfileCode = @profileCode AND Status = 'ACTIVE' AND IsDeleted = 0;
            """, new { profileCode })
            ?? throw new BusinessRuleException("AI_PROFILE_NOT_CONFIGURED", $"Chưa cấu hình hồ sơ mô hình AI '{profileCode}'.");

        var rows = (await QueryAsync<CandidateRow>("""
            SELECT x.SeqNo, x.OnConditions, m.Id AS ModelId, m.ModelKey, m.CapabilitiesJson, m.MaxOutputTokens, m.InputCostPerMTok, m.OutputCostPerMTok,
                   m.CacheReadCostPerMTok, m.CacheWriteCostPerMTok, m.BillingCurrency, p.ProviderCode, p.BaseUrl, p.ApiKeySecretName, p.DataResidency
            FROM (SELECT CAST(0 AS smallint) AS SeqNo, CAST(NULL AS nvarchar(200)) AS OnConditions, @PrimaryModelId AS ModelId
                  UNION ALL
                  SELECT SeqNo, OnConditions, ModelId FROM ai.ModelProfileFallback WHERE ProfileId = @Id) x
            JOIN ai.ModelCatalog m ON m.Id = x.ModelId AND m.Status = 'ACTIVE' AND m.IsDeleted = 0
            JOIN ai.Provider p ON p.Id = m.ProviderId AND p.IsActive = 1 AND p.IsDeleted = 0
            ORDER BY x.SeqNo;
            """, new { profile.Id, profile.PrimaryModelId })).ToList();

        var candidates = new List<ModelCandidate>();
        foreach (var r in rows)
        {
            if (!_providers.ContainsKey(r.ProviderCode)) { logger.LogWarning("AI provider {Provider} has no adapter", r.ProviderCode); continue; }
            var key = secrets.Get(r.ApiKeySecretName);
            if (key is null) { logger.LogWarning("AI secret {Secret} is not configured on this host", r.ApiKeySecretName); continue; }
            candidates.Add(new ModelCandidate(r.SeqNo, new ModelBinding(r.ModelId, r.ModelKey, r.ProviderCode, r.BaseUrl, key,
                    ModelCapabilities.Parse(r.CapabilitiesJson)), r.DataResidency, ParseConditions(r.OnConditions), r.InputCostPerMTok,
                r.OutputCostPerMTok, r.CacheReadCostPerMTok, r.CacheWriteCostPerMTok, r.BillingCurrency, r.MaxOutputTokens));
        }

        var policies = (await QueryAsync<PolicyRow>("""
            SELECT Id, DataClass, AllowedResidency, PiiHandling, ContentLogging, ConversationRetentionDays
            FROM ai.DataPolicy WHERE Status = 'APPROVED' AND IsDeleted = 0;
            """)).Select(p => new ApprovedDataPolicy(p.Id, ParseClass(p.DataClass),
                p.AllowedResidency.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal),
                p.PiiHandling, p.ContentLogging, p.ConversationRetentionDays))
            .ToDictionary(p => p.DataClass);

        return new AiSession(profile.ProfileCode, profile.Effort, profile.MaxOutputTokens, TimeSpan.FromSeconds(profile.TimeoutSeconds),
            ParseClass(profile.MaxDataClass), candidates, policies);
    }

    /// <summary>Checks that data of this class may leave for a model of the session; throws the matching error otherwise.</summary>
    public static IReadOnlyList<ModelCandidate> EnsureSendable(AiSession s, DataClass c)
    {
        if (c > s.ProfileMaxDataClass)
            throw new BusinessRuleException("AI_DATA_CLASS_NOT_ALLOWED", $"Hồ sơ AI '{s.ProfileCode}' không được gửi dữ liệu mức {ClassCode(c)}.");
        if (s.PolicyFor(c) is null)
            throw new BusinessRuleException("AI_DATA_POLICY_NOT_CONFIGURED",
                $"Chưa có chính sách dữ liệu AI được phê duyệt cho mức {ClassCode(c)} (BQ-45). Không gửi dữ liệu ra ngoài khi chưa có chính sách.");
        var list = s.CandidatesFor(c);
        if (list.Count == 0)
            throw new BusinessRuleException("AI_NO_ALLOWED_MODEL",
                $"Không có mô hình nào của hồ sơ '{s.ProfileCode}' đáp ứng chính sách dữ liệu mức {ClassCode(c)} (nơi lưu trữ dữ liệu, khóa API, trạng thái).");
        return list;
    }

    public async Task<GatewayResult> CompleteAsync(GatewayCall g, CancellationToken ct)
    {
        var candidates = EnsureSendable(g.Session, g.DataClass);
        string? firstModel = null, fallbackReason = null;
        LlmResult? lastRefusal = null;
        ModelCandidate? refusedBy = null;

        for (var i = 0; i < candidates.Count; i++)
        {
            var m = candidates[i];
            var maxOut = Math.Min(g.Call.MaxOutputTokens, m.MaxOutputTokens);
            var call = g.Call with { MaxOutputTokens = maxOut, Effort = g.Session.Effort };
            var reservation = await ReserveAsync(m, call);
            var sw = Stopwatch.StartNew();
            var fromModel = firstModel is null || firstModel == m.Binding.ModelKey ? null : firstModel;
            firstModel ??= m.Binding.ModelKey;
            try
            {
                var result = await _providers[m.Binding.ProviderCode].CompleteAsync(m.Binding, call, g.Session.Timeout, ct);
                var cost = CostOf(m, result.Usage);
                await SettleAsync(reservation, cost);
                await store.LogUsageAsync(new UsageEntry(g.UserId, g.LegalEntityId, g.ConversationId, call.Feature, g.Session.ProfileCode,
                    m.Binding.ProviderCode, result.ModelServed, fromModel, fromModel is null ? null : fallbackReason, result.Usage.InputTokens,
                    result.Usage.OutputTokens, result.Usage.CacheReadTokens, result.Usage.CacheWriteTokens, cost, (int)sw.ElapsedMilliseconds,
                    result.StopReason, call.TraceId) { AgentCode = g.AgentCode });
                if (result.StopReason == "refusal" && i + 1 < candidates.Count && candidates[i + 1].OnConditions.Contains("REFUSAL"))
                {
                    lastRefusal = result; refusedBy = m; fallbackReason = "REFUSAL";
                    continue;
                }
                return new GatewayResult(result, m.Binding.ProviderCode, m.Binding.ModelKey, i > 0);
            }
            catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested)
            {
                await SettleAsync(reservation, 0m);
                var cls = _providers[m.Binding.ProviderCode].Classify(ex);
                var condition = cls switch { LlmErrorClass.Transient => "TRANSIENT", LlmErrorClass.RateLimit => "RATE_LIMIT", _ => null };
                await store.LogUsageAsync(new UsageEntry(g.UserId, g.LegalEntityId, g.ConversationId, call.Feature, g.Session.ProfileCode,
                    m.Binding.ProviderCode, m.Binding.ModelKey, fromModel, fromModel is null ? null : fallbackReason, 0, 0, 0, 0, 0m,
                    (int)sw.ElapsedMilliseconds, "ERROR_" + cls.ToString().ToUpperInvariant(), call.TraceId) { AgentCode = g.AgentCode });
                logger.LogWarning("AI call failed: {Provider} {Model} {ErrorClass} ({Type}) trace {TraceId}", m.Binding.ProviderCode, m.Binding.ModelKey, cls,
                    ex.GetType().Name, call.TraceId);
                if (condition is null)
                    throw new UpstreamException("AI_PROVIDER_ERROR", "Nhà cung cấp AI từ chối yêu cầu (cấu hình hoặc yêu cầu không hợp lệ). Mã truy vết: " + call.TraceId);
                if (i + 1 < candidates.Count && candidates[i + 1].OnConditions.Contains(condition)) { fallbackReason = condition; continue; }
                break;
            }
            catch
            {
                await SettleAsync(reservation, 0m);
                throw;
            }
        }

        if (lastRefusal is not null && refusedBy is not null) // every fallback also refused or failed: report the refusal
            return new GatewayResult(lastRefusal, refusedBy.Binding.ProviderCode, refusedBy.Binding.ModelKey, refusedBy != candidates[0]);
        throw new UpstreamException("AI_PROVIDER_UNAVAILABLE",
            "Dịch vụ AI tạm thời không phản hồi. Hệ thống vẫn hoạt động bình thường; vui lòng thử lại sau.");
    }

    // ------------------------------------------------------------------ budget

    private sealed record Reservation(long BudgetId, decimal Amount);

    /// <summary>Estimate: input ≈ characters / 3 tokens at the input price + the whole output allowance at the output price.</summary>
    internal static decimal Estimate(ModelCandidate m, LlmCall call)
    {
        long chars = call.SystemPrompt.Length + call.Tools.Sum(t => t.Description.Length + t.InputSchema.GetRawText().Length);
        foreach (var msg in call.Messages)
            foreach (var c in msg.Content)
                chars += c switch
                {
                    TextContent t => t.Text.Length, ToolResultContent r => r.Content.Length, ToolUseContent u => u.Input.GetRawText().Length,
                    OpaqueContent o => o.Json.Length, _ => 0,
                };
        return Math.Round((chars / 3m * m.InputCostPerMTok + call.MaxOutputTokens * m.OutputCostPerMTok) / 1_000_000m, 4, MidpointRounding.AwayFromZero);
    }

    internal static decimal CostOf(ModelCandidate m, LlmUsage u) => Math.Round(
        (u.InputTokens * m.InputCostPerMTok + u.OutputTokens * m.OutputCostPerMTok + u.CacheReadTokens * m.CacheReadCostPerMTok
         + u.CacheWriteTokens * m.CacheWriteCostPerMTok) / 1_000_000m, 4, MidpointRounding.AwayFromZero);

    /// <summary>Budget month in Vietnam time (yyyy-MM).</summary>
    private string PeriodMonth() => clock.BusinessToday.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

    private async Task<Reservation> ReserveAsync(ModelCandidate m, LlmCall call)
    {
        var amount = Estimate(m, call);
        var period = PeriodMonth();
        var id = await FirstAsync<long?>("""
            UPDATE ai.UsageBudget SET ReservedCost = ReservedCost + @amount, UpdatedAt = SYSUTCDATETIME()
            OUTPUT inserted.Id
            WHERE PeriodMonth = @period AND IsDeleted = 0 AND Currency = @BillingCurrency AND UsedCost + ReservedCost + @amount <= CostLimit;
            """, new { amount, period, m.BillingCurrency });
        if (id is { } budgetId) return new Reservation(budgetId, amount);

        var budget = await FirstAsync<BudgetRow>(
            "SELECT CostLimit, UsedCost, Currency FROM ai.UsageBudget WHERE PeriodMonth = @period AND IsDeleted = 0;", new { period });
        if (budget is null)
            throw new BusinessRuleException("AI_BUDGET_NOT_CONFIGURED", $"Chưa đặt ngân sách AI cho tháng {period}. AI không chạy khi chưa có ngân sách.");
        if (!string.Equals(budget.Currency, m.BillingCurrency, StringComparison.Ordinal))
            throw new BusinessRuleException("AI_BUDGET_CURRENCY_MISMATCH",
                $"Ngân sách AI tính bằng {budget.Currency} nhưng mô hình tính phí bằng {m.BillingCurrency}.");
        throw new BusinessRuleException("AI_BUDGET_EXCEEDED", $"Đã dùng hết ngân sách AI tháng {period}. Quản trị viên có thể điều chỉnh ngân sách.");
    }

    private Task SettleAsync(Reservation r, decimal actual) => ExecAsync("""
        UPDATE ai.UsageBudget
        SET ReservedCost = CASE WHEN ReservedCost >= @Amount THEN ReservedCost - @Amount ELSE 0 END, UsedCost = UsedCost + @actual,
            UpdatedAt = SYSUTCDATETIME()
        WHERE Id = @BudgetId;
        """, new { r.BudgetId, r.Amount, actual });

    // ------------------------------------------------------------------ parsing

    public static DataClass ParseClass(string code) => code switch
    {
        "PUBLIC" => DataClass.Public, "INTERNAL" => DataClass.Internal, "CONFIDENTIAL" => DataClass.Confidential, "SECRET" => DataClass.Secret,
        _ => throw new InvalidOperationException($"Unknown data class {code}."),
    };

    public static string ClassCode(DataClass c) => c.ToString().ToUpperInvariant();

    internal static IReadOnlySet<string> ParseConditions(string? csv) =>
        (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);

    private sealed record SettingRow(bool AiEnabled, string? DisabledReason);
    private sealed record BudgetRow(decimal CostLimit, decimal UsedCost, string Currency);

    private sealed record ProfileRow(long Id, string ProfileCode, long PrimaryModelId, string? Effort, int MaxOutputTokens, int TimeoutSeconds,
        string MaxDataClass);

    private sealed record CandidateRow(short SeqNo, string? OnConditions, long ModelId, string ModelKey, string CapabilitiesJson, int MaxOutputTokens,
        decimal InputCostPerMTok, decimal OutputCostPerMTok, decimal CacheReadCostPerMTok, decimal CacheWriteCostPerMTok, string BillingCurrency,
        string ProviderCode, string? BaseUrl, string ApiKeySecretName, string DataResidency);

    private sealed record PolicyRow(long Id, string DataClass, string AllowedResidency, string PiiHandling, string ContentLogging,
        int ConversationRetentionDays);
}
