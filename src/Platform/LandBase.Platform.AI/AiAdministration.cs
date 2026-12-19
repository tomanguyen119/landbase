using System.Text.Json;
using System.Text.RegularExpressions;
using LandBase.Platform.Abstractions;
using LandBase.Platform.AI.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.AI;

public sealed record AiSettingDto(bool AiEnabled, string? DisabledReason, DateTime? UpdatedAt);
public sealed record ProviderRequest(string ProviderCode, string DisplayName, string? BaseUrl, string ApiKeySecretName, string DataResidency);
public sealed record ProviderDto(long Id, string ProviderCode, string DisplayName, string? BaseUrl, string ApiKeySecretName, string DataResidency,
    bool IsActive, bool SecretPresent);
public sealed record ModelRequest(long ProviderId, string ModelKey, string DisplayName, string CapabilitiesJson, int MaxOutputTokens,
    decimal InputCostPerMTok, decimal OutputCostPerMTok, decimal CacheReadCostPerMTok, decimal CacheWriteCostPerMTok, string BillingCurrency);
public sealed record ModelDto(long Id, long ProviderId, string ModelKey, string DisplayName, string CapabilitiesJson, int MaxOutputTokens,
    decimal InputCostPerMTok, decimal OutputCostPerMTok, decimal CacheReadCostPerMTok, decimal CacheWriteCostPerMTok, string BillingCurrency, string Status);
public sealed record FallbackRequest(long ModelId, string OnConditions);
public sealed record ProfileRequest(string ProfileCode, long PrimaryModelId, string? Effort, int MaxOutputTokens, int TimeoutSeconds, string MaxDataClass,
    IReadOnlyList<FallbackRequest>? Fallbacks);
public sealed record FallbackDto(int SeqNo, long ModelId, string OnConditions);
public sealed record ProfileDto(long Id, string ProfileCode, long PrimaryModelId, string? Effort, int MaxOutputTokens, int TimeoutSeconds,
    string MaxDataClass, string Status)
{
    public IReadOnlyList<FallbackDto> Fallbacks { get; init; } = [];
}
public sealed record BudgetRequest(string PeriodMonth, decimal CostLimit, decimal SoftLimitPct, string Currency);
public sealed record BudgetDto(long Id, string PeriodMonth, decimal CostLimit, decimal UsedCost, decimal ReservedCost, decimal SoftLimitPct, string Currency);
public sealed record DataPolicyRequest(string DataClass, string AllowedResidency, string PiiHandling, string ContentLogging, int ConversationRetentionDays,
    string? Note);
public sealed record DataPolicyDto(long Id, string DataClass, string AllowedResidency, string PiiHandling, string ContentLogging,
    int ConversationRetentionDays, string? Note, string Status, long? CreatedBy, DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt,
    long? ApprovedBy, DateTime? ApprovedAt);
public sealed record UsageSummaryDto(string PeriodMonth, string Feature, string Model, int Calls, long TokensIn, long TokensOut, decimal Cost);
/// <summary>ADR-099 usage report: one row per value of the grouping (agent, user, legal entity, feature, model, day) within the filters.</summary>
public sealed record UsageReportRow(string Key, string Label, int Calls, long TokensIn, long TokensOut, decimal Cost, int Errors);
public sealed record UsageReport(string PeriodMonth, string GroupBy, int Calls, long TokensIn, long TokensOut, decimal Cost, IReadOnlyList<UsageReportRow> Rows);
public sealed record UsageReportQuery(string? PeriodMonth, string? GroupBy, string? AgentCode, long? UserId, long? LegalEntityId, string? Feature);

/// <summary>
/// Configuration of the AI platform (09 §2). Turning AI on/off, providers, models, profiles and budgets need ai.admin.manage (critical,
/// step-up); data policies are drafted with ai.datapolicy.manage and take effect only after approval through workflow AI_DATA_POLICY by
/// someone else holding ai.datapolicy.approve (human only). Every change is audited. API keys are never stored here: only the name of the
/// host secret.
/// </summary>
public sealed partial class AiAdministration(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IWorkflowEngine workflow, IAuditLog audit,
    AiSecrets secrets, IClock clock, IUserDirectory users, ILegalEntityDirectory legalEntities) : RepositoryBase(db)
{
    public static readonly IReadOnlyList<string> DataClasses = ["PUBLIC", "INTERNAL", "CONFIDENTIAL", "SECRET"];
    private static readonly string[] Residencies = ["VN", "FOREIGN", "SELF_HOSTED"];
    private static readonly string[] Efforts = ["low", "medium", "high", "xhigh", "max"];
    private static readonly string[] Conditions = ["TRANSIENT", "RATE_LIMIT", "REFUSAL"];

    // ------------------------------------------------------------------ kill switch

    public async Task<AiSettingDto> GetSettingAsync()
    {
        permissions.Ensure(PlatformPermissions.AiUsageView);
        return await FirstAsync<AiSettingDto>("SELECT AiEnabled, DisabledReason, UpdatedAt FROM ai.Setting WHERE IsDeleted = 0;")
               ?? new AiSettingDto(false, null, null);
    }

    /// <summary>Turning AI off always works and takes effect on the next call; turning it on requires nothing else here – the gateway still
    /// refuses until a data policy is approved and a budget is set.</summary>
    public async Task<AiSettingDto> SetEnabledAsync(bool enabled, string? reason, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AiAdminManage);
        if (!enabled && string.IsNullOrWhiteSpace(reason)) throw ValidationException.For("reason", "Phải nêu lý do tắt AI.");
        if (reason is { Length: > 500 }) throw ValidationException.For("reason", "Lý do tối đa 500 ký tự.");
        return await Db.InTransactionAsync(async () =>
        {
            var before = await FirstAsync<AiSettingDto>("SELECT AiEnabled, DisabledReason, UpdatedAt FROM ai.Setting WITH (UPDLOCK, HOLDLOCK) WHERE IsDeleted = 0;");
            var r = enabled ? null : reason!.Trim();
            if (before is null)
                await ExecAsync("INSERT ai.Setting (TenantId, AiEnabled, DisabledReason, CreatedBy) VALUES (@TenantId, @enabled, @r, @UserId);",
                    new { me.TenantId, enabled, r, me.UserId });
            else
                await ExecAsync("""
                    UPDATE ai.Setting SET AiEnabled = @enabled, DisabledReason = @r, UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME() WHERE IsDeleted = 0;
                    """, new { enabled, r, me.UserId });
            await audit.WriteAsync(enabled ? "AI_ENABLE" : "AI_DISABLE", "ai.Setting", null, before, new { enabled, reason = r }, ct: ct);
            return (await FirstAsync<AiSettingDto>("SELECT AiEnabled, DisabledReason, UpdatedAt FROM ai.Setting WHERE IsDeleted = 0;"))!;
        }, ct: ct);
    }

    // ------------------------------------------------------------------ providers and models

    public async Task<IReadOnlyList<ProviderDto>> ListProvidersAsync()
    {
        permissions.Ensure(PlatformPermissions.AiUsageView);
        var rows = await QueryAsync<(long Id, string ProviderCode, string DisplayName, string? BaseUrl, string ApiKeySecretName, string DataResidency,
            bool IsActive)>("""
            SELECT Id, ProviderCode, DisplayName, BaseUrl, ApiKeySecretName, DataResidency, IsActive FROM ai.Provider WHERE IsDeleted = 0 ORDER BY Id;
            """);
        return rows.Select(r => new ProviderDto(r.Id, r.ProviderCode, r.DisplayName, r.BaseUrl, r.ApiKeySecretName, r.DataResidency, r.IsActive,
            secrets.Get(r.ApiKeySecretName) is not null)).ToList();
    }

    public async Task<long> CreateProviderAsync(ProviderRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AiAdminManage);
        if (r.ProviderCode != "ANTHROPIC") throw ValidationException.For("providerCode", "Hiện chỉ hỗ trợ ANTHROPIC.");
        Require(r.DisplayName, "displayName", 255);
        if (!SecretName().IsMatch(r.ApiKeySecretName ?? ""))
            throw ValidationException.For("apiKeySecretName", "Tên bí mật (không phải khóa API): chữ, số, '_' hoặc '-', tối đa 100 ký tự.");
        if (r.BaseUrl is { Length: > 0 } && (!Uri.TryCreate(r.BaseUrl, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || r.BaseUrl.Length > 500))
            throw ValidationException.For("baseUrl", "Địa chỉ phải là URL https tuyệt đối.");
        if (!Residencies.Contains(r.DataResidency)) throw ValidationException.For("dataResidency", "VN, FOREIGN hoặc SELF_HOSTED.");
        return await Db.InTransactionAsync(async () =>
        {
            var id = await ScalarAsync<long>("""
                INSERT ai.Provider (TenantId, ProviderCode, DisplayName, BaseUrl, ApiKeySecretName, DataResidency, IsActive, CreatedBy)
                OUTPUT inserted.Id VALUES (@TenantId, @ProviderCode, @DisplayName, @BaseUrl, @ApiKeySecretName, @DataResidency, 1, @UserId);
                """, new { me.TenantId, r.ProviderCode, DisplayName = r.DisplayName.Trim(), BaseUrl = NullIfEmpty(r.BaseUrl), r.ApiKeySecretName,
                r.DataResidency, me.UserId });
            await audit.WriteAsync("CREATE", "ai.Provider", id, after: r, ct: ct);
            return id;
        }, ct: ct);
    }

    public async Task<IReadOnlyList<ModelDto>> ListModelsAsync()
    {
        permissions.Ensure(PlatformPermissions.AiUsageView);
        return (await QueryAsync<ModelDto>("""
            SELECT Id, ProviderId, ModelKey, DisplayName, CapabilitiesJson, MaxOutputTokens, InputCostPerMTok, OutputCostPerMTok, CacheReadCostPerMTok,
                   CacheWriteCostPerMTok, BillingCurrency, Status
            FROM ai.ModelCatalog WHERE IsDeleted = 0 ORDER BY Id;
            """)).ToList();
    }

    /// <summary>Model identifiers and capabilities are data entered by the administrator from the provider's documentation – the code
    /// never hard-codes a model name.</summary>
    public async Task<long> CreateModelAsync(ModelRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AiAdminManage);
        if (!ModelKey().IsMatch(r.ModelKey ?? "")) throw ValidationException.For("modelKey", "Mã mô hình không hợp lệ.");
        Require(r.DisplayName, "displayName", 255);
        ModelCapabilities caps;
        try { caps = ModelCapabilities.Parse(r.CapabilitiesJson ?? ""); }
        catch (JsonException) { throw ValidationException.For("capabilitiesJson", "Phải là JSON, ví dụ {\"effortLevels\":[\"low\",\"medium\",\"high\"],\"strictTools\":true}."); }
        if (caps.EffortLevels.Any(e => !Efforts.Contains(e))) throw ValidationException.For("capabilitiesJson", "effortLevels chỉ gồm low/medium/high/xhigh/max.");
        if (r.MaxOutputTokens is < 256 or > 1_000_000) throw ValidationException.For("maxOutputTokens", "256 – 1.000.000.");
        if (new[] { r.InputCostPerMTok, r.OutputCostPerMTok, r.CacheReadCostPerMTok, r.CacheWriteCostPerMTok }.Any(c => c < 0 || c > 100_000_000))
            throw ValidationException.For("cost", "Đơn giá không hợp lệ.");
        if (!Currency().IsMatch(r.BillingCurrency ?? "")) throw ValidationException.For("billingCurrency", "Mã tiền tệ 3 chữ in hoa (USD, VND…).");
        return await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM ai.Provider WHERE Id = @ProviderId AND IsDeleted = 0", new { r.ProviderId }) == 0)
                throw new NotFoundException("Nhà cung cấp AI", r.ProviderId);
            var id = await ScalarAsync<long>("""
                INSERT ai.ModelCatalog (TenantId, ProviderId, ModelKey, DisplayName, CapabilitiesJson, MaxOutputTokens, InputCostPerMTok, OutputCostPerMTok,
                                        CacheReadCostPerMTok, CacheWriteCostPerMTok, BillingCurrency, Status, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @ProviderId, @ModelKey, @DisplayName, @CapabilitiesJson, @MaxOutputTokens, @InputCostPerMTok, @OutputCostPerMTok,
                        @CacheReadCostPerMTok, @CacheWriteCostPerMTok, @BillingCurrency, 'ACTIVE', @UserId);
                """, new
            {
                me.TenantId, r.ProviderId, r.ModelKey, DisplayName = r.DisplayName.Trim(), r.CapabilitiesJson, r.MaxOutputTokens, r.InputCostPerMTok,
                r.OutputCostPerMTok, r.CacheReadCostPerMTok, r.CacheWriteCostPerMTok, r.BillingCurrency, me.UserId,
            });
            await audit.WriteAsync("CREATE", "ai.ModelCatalog", id, after: r, ct: ct);
            return id;
        }, ct: ct);
    }

    public async Task SetModelStatusAsync(long id, string status, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AiAdminManage);
        if (status is not ("ACTIVE" or "INACTIVE")) throw ValidationException.For("status", "ACTIVE hoặc INACTIVE.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("UPDATE ai.ModelCatalog SET Status = @status, UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME() WHERE Id = @id AND IsDeleted = 0",
                    new { id, status, me.UserId }) == 0) throw new NotFoundException("Mô hình AI", id);
            await audit.WriteAsync("SET_STATUS", "ai.ModelCatalog", id, after: new { status }, ct: ct);
        }, ct: ct);
    }

    // ------------------------------------------------------------------ profiles

    public async Task<IReadOnlyList<ProfileDto>> ListProfilesAsync()
    {
        permissions.Ensure(PlatformPermissions.AiUsageView);
        var profiles = (await QueryAsync<ProfileDto>("""
            SELECT Id, ProfileCode, PrimaryModelId, Effort, MaxOutputTokens, TimeoutSeconds, MaxDataClass, Status FROM ai.ModelProfile WHERE IsDeleted = 0
            ORDER BY ProfileCode;
            """)).ToList();
        var fallbacks = (await QueryAsync<(long ProfileId, short SeqNo, long ModelId, string OnConditions)>(
            "SELECT ProfileId, SeqNo, ModelId, OnConditions FROM ai.ModelProfileFallback ORDER BY ProfileId, SeqNo;")).ToList();
        return profiles.Select(p => p with
        {
            Fallbacks = fallbacks.Where(f => f.ProfileId == p.Id).Select(f => new FallbackDto(f.SeqNo, f.ModelId, f.OnConditions)).ToList(),
        }).ToList();
    }

    /// <summary>Creates or replaces a profile and its fallback chain. Effort must be one the primary model lists; fallbacks are distinct models.</summary>
    public async Task<long> SaveProfileAsync(ProfileRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AiAdminManage);
        if (!ProfileCode().IsMatch(r.ProfileCode ?? "")) throw ValidationException.For("profileCode", "Mã hồ sơ: chữ in hoa, số, '_' (tối đa 50).");
        if (r.MaxOutputTokens is < 256 or > 1_000_000) throw ValidationException.For("maxOutputTokens", "256 – 1.000.000.");
        if (r.TimeoutSeconds is < 5 or > 900) throw ValidationException.For("timeoutSeconds", "5 – 900 giây.");
        if (!DataClasses.Contains(r.MaxDataClass)) throw ValidationException.For("maxDataClass", "PUBLIC, INTERNAL, CONFIDENTIAL hoặc SECRET.");
        var fallbacks = r.Fallbacks ?? [];
        if (fallbacks.Count > 5) throw ValidationException.For("fallbacks", "Tối đa 5 mô hình dự phòng.");
        foreach (var f in fallbacks)
        {
            var conds = AiGateway.ParseConditions(f.OnConditions);
            if (conds.Count == 0 || conds.Any(c => !Conditions.Contains(c)))
                throw ValidationException.For("fallbacks", "Điều kiện dự phòng: TRANSIENT, RATE_LIMIT, REFUSAL.");
        }
        var modelIds = fallbacks.Select(f => f.ModelId).Prepend(r.PrimaryModelId).ToList();
        if (modelIds.Distinct().Count() != modelIds.Count) throw ValidationException.For("fallbacks", "Mỗi mô hình chỉ xuất hiện một lần trong chuỗi.");

        return await Db.InTransactionAsync(async () =>
        {
            var models = (await QueryAsync<(long Id, string CapabilitiesJson, int MaxOutputTokens)>(
                "SELECT Id, CapabilitiesJson, MaxOutputTokens FROM ai.ModelCatalog WHERE Id IN @modelIds AND IsDeleted = 0", new { modelIds }))
                .ToDictionary(m => m.Id);
            if (modelIds.FirstOrDefault(x => !models.ContainsKey(x)) is var missing and > 0) throw new NotFoundException("Mô hình AI", missing);
            var primary = models[r.PrimaryModelId];
            if (r.Effort is not null && !ModelCapabilities.Parse(primary.CapabilitiesJson).EffortLevels.Contains(r.Effort))
                throw ValidationException.For("effort", "Mô hình chính không hỗ trợ mức effort này (theo danh mục mô hình).");
            if (r.MaxOutputTokens > primary.MaxOutputTokens) throw ValidationException.For("maxOutputTokens", "Vượt giới hạn đầu ra của mô hình chính.");

            var id = await FirstAsync<long?>("SELECT Id FROM ai.ModelProfile WITH (UPDLOCK, HOLDLOCK) WHERE ProfileCode = @ProfileCode AND IsDeleted = 0",
                new { r.ProfileCode });
            var args = new { me.TenantId, r.ProfileCode, r.PrimaryModelId, r.Effort, r.MaxOutputTokens, r.TimeoutSeconds, r.MaxDataClass, me.UserId };
            if (id is null)
                id = await ScalarAsync<long>("""
                    INSERT ai.ModelProfile (TenantId, ProfileCode, PrimaryModelId, Effort, MaxOutputTokens, TimeoutSeconds, MaxDataClass, Status, CreatedBy)
                    OUTPUT inserted.Id VALUES (@TenantId, @ProfileCode, @PrimaryModelId, @Effort, @MaxOutputTokens, @TimeoutSeconds, @MaxDataClass, 'ACTIVE', @UserId);
                    """, args);
            else
                await ExecAsync("""
                    UPDATE ai.ModelProfile SET PrimaryModelId = @PrimaryModelId, Effort = @Effort, MaxOutputTokens = @MaxOutputTokens,
                           TimeoutSeconds = @TimeoutSeconds, MaxDataClass = @MaxDataClass, Status = 'ACTIVE', UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME()
                    WHERE ProfileCode = @ProfileCode AND IsDeleted = 0;
                    """, args);
            // The fallback chain is configuration: replaced as a whole (the old one is in the audit trail).
            await ExecAsync("DELETE ai.ModelProfileFallback WHERE ProfileId = @id", new { id });
            for (var i = 0; i < fallbacks.Count; i++)
                await ExecAsync("""
                    INSERT ai.ModelProfileFallback (TenantId, ProfileId, SeqNo, ModelId, OnConditions, CreatedBy)
                    VALUES (@TenantId, @id, @seq, @ModelId, @conditions, @UserId);
                    """, new { me.TenantId, id, seq = (short)(i + 1), fallbacks[i].ModelId,
                    conditions = string.Join(',', AiGateway.ParseConditions(fallbacks[i].OnConditions).OrderBy(c => c, StringComparer.Ordinal)), me.UserId });
            await audit.WriteAsync("SAVE", "ai.ModelProfile", id, after: r, ct: ct);
            return id.Value;
        }, ct: ct);
    }

    // ------------------------------------------------------------------ budget

    public async Task<IReadOnlyList<BudgetDto>> ListBudgetsAsync()
    {
        permissions.Ensure(PlatformPermissions.AiUsageView);
        return (await QueryAsync<BudgetDto>("""
            SELECT Id, PeriodMonth, CostLimit, UsedCost, ReservedCost, SoftLimitPct, Currency FROM ai.UsageBudget WHERE IsDeleted = 0 ORDER BY PeriodMonth DESC;
            """)).ToList();
    }

    public async Task<BudgetDto> SetBudgetAsync(BudgetRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AiAdminManage);
        if (!Period().IsMatch(r.PeriodMonth ?? "")) throw ValidationException.For("periodMonth", "Định dạng yyyy-MM.");
        if (string.CompareOrdinal(r.PeriodMonth, clock.BusinessToday.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture)) < 0)
            throw ValidationException.For("periodMonth", "Không sửa ngân sách của tháng đã qua.");
        if (r.CostLimit is < 0 or > 1_000_000_000_000m) throw ValidationException.For("costLimit", "Hạn mức không hợp lệ.");
        if (r.SoftLimitPct is < 1 or > 100) throw ValidationException.For("softLimitPct", "1 – 100.");
        if (!Currency().IsMatch(r.Currency ?? "")) throw ValidationException.For("currency", "Mã tiền tệ 3 chữ in hoa.");
        return await Db.InTransactionAsync(async () =>
        {
            var before = await FirstAsync<BudgetDto>("""
                SELECT Id, PeriodMonth, CostLimit, UsedCost, ReservedCost, SoftLimitPct, Currency FROM ai.UsageBudget WITH (UPDLOCK, HOLDLOCK)
                WHERE PeriodMonth = @PeriodMonth AND IsDeleted = 0;
                """, new { r.PeriodMonth });
            if (before is not null && before.Currency != r.Currency && before.UsedCost + before.ReservedCost > 0)
                throw new BusinessRuleException("AI_BUDGET_CURRENCY_LOCKED", "Tháng này đã phát sinh chi phí; không đổi tiền tệ của ngân sách.");
            if (before is null)
                await ExecAsync("""
                    INSERT ai.UsageBudget (TenantId, PeriodMonth, CostLimit, UsedCost, ReservedCost, SoftLimitPct, Currency, CreatedBy)
                    VALUES (@TenantId, @PeriodMonth, @CostLimit, 0, 0, @SoftLimitPct, @Currency, @UserId);
                    """, new { me.TenantId, r.PeriodMonth, r.CostLimit, r.SoftLimitPct, r.Currency, me.UserId });
            else
                await ExecAsync("""
                    UPDATE ai.UsageBudget SET CostLimit = @CostLimit, SoftLimitPct = @SoftLimitPct, Currency = @Currency, UpdatedBy = @UserId,
                           UpdatedAt = SYSUTCDATETIME() WHERE Id = @Id;
                    """, new { before.Id, r.CostLimit, r.SoftLimitPct, r.Currency, me.UserId });
            var after = (await FirstAsync<BudgetDto>("""
                SELECT Id, PeriodMonth, CostLimit, UsedCost, ReservedCost, SoftLimitPct, Currency FROM ai.UsageBudget WHERE PeriodMonth = @PeriodMonth AND IsDeleted = 0;
                """, new { r.PeriodMonth }))!;
            await audit.WriteAsync("SET_BUDGET", "ai.UsageBudget", after.Id, before, after, ct: ct);
            return after;
        }, ct: ct);
    }

    public async Task<IReadOnlyList<UsageSummaryDto>> UsageAsync(string periodMonth)
    {
        permissions.Ensure(PlatformPermissions.AiUsageView);
        if (!Period().IsMatch(periodMonth ?? "")) throw ValidationException.For("periodMonth", "Định dạng yyyy-MM.");
        var first = DateOnly.ParseExact(periodMonth + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        // Vietnam month boundaries in UTC (UTC+7, no daylight saving).
        var from = first.ToDateTime(TimeOnly.MinValue).AddHours(-7);
        var to = first.AddMonths(1).ToDateTime(TimeOnly.MinValue).AddHours(-7);
        return (await QueryAsync<UsageSummaryDto>("""
            SELECT @periodMonth AS PeriodMonth, Feature, Model, COUNT(*) AS Calls, SUM(CAST(TokensIn AS bigint)) AS TokensIn,
                   SUM(CAST(TokensOut AS bigint)) AS TokensOut, SUM(Cost) AS Cost
            FROM ai.UsageLog WHERE CreatedAt >= @from AND CreatedAt < @to
            GROUP BY Feature, Model ORDER BY Feature, Model;
            """, new { periodMonth, from, to })).ToList();
    }

    public static readonly IReadOnlyList<string> UsageGroupings = ["agent", "user", "legalEntity", "feature", "model", "day"];

    /// <summary>
    /// Usage and cost of a month (Vietnam time) grouped by agent, user, legal entity, feature, model or day, with optional filters (ADR-099).
    /// Reads ai.UsageLog only (one row per model attempt, errors included with zero cost); names come from the identity / legal entity
    /// directories. Calls made before V162 have no agent: they are grouped under "(chưa ghi nhận)".
    /// </summary>
    public async Task<UsageReport> UsageReportAsync(UsageReportQuery q)
    {
        permissions.Ensure(PlatformPermissions.AiUsageView);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var period = q.PeriodMonth ?? clock.BusinessToday.ToString("yyyy-MM", inv);
        if (!Period().IsMatch(period)) throw ValidationException.For("periodMonth", "Định dạng yyyy-MM.");
        var groupBy = q.GroupBy ?? "agent";
        var column = groupBy switch
        {
            "agent" => "ISNULL(AgentCode, N'')", "user" => "ISNULL(CAST(UserId AS nvarchar(20)), N'')",
            "legalEntity" => "ISNULL(CAST(LegalEntityId AS nvarchar(20)), N'')", "feature" => "Feature", "model" => "Model",
            "day" => "CONVERT(nvarchar(10), CAST(DATEADD(HOUR, 7, CreatedAt) AS date), 23)",
            _ => throw ValidationException.For("groupBy", string.Join(", ", UsageGroupings)),
        };
        var first = DateOnly.ParseExact(period + "-01", "yyyy-MM-dd", inv);
        var from = first.ToDateTime(TimeOnly.MinValue).AddHours(-7);
        var to = first.AddMonths(1).ToDateTime(TimeOnly.MinValue).AddHours(-7);
        var agent = string.IsNullOrWhiteSpace(q.AgentCode) ? null : q.AgentCode.Trim().ToUpperInvariant();
        var feature = string.IsNullOrWhiteSpace(q.Feature) ? null : q.Feature.Trim().ToUpperInvariant();
        var rows = (await QueryAsync<UsageAggregate>($"""
            SELECT {column} AS GroupKey, COUNT(*) AS Calls, SUM(CAST(TokensIn AS bigint)) AS TokensIn, SUM(CAST(TokensOut AS bigint)) AS TokensOut,
                   SUM(Cost) AS Cost, SUM(CASE WHEN StopReason LIKE 'ERROR[_]%' THEN 1 ELSE 0 END) AS Errors
            FROM ai.UsageLog
            WHERE CreatedAt >= @from AND CreatedAt < @to AND (@agent IS NULL OR AgentCode = @agent) AND (@userId IS NULL OR UserId = @userId)
              AND (@legalEntityId IS NULL OR LegalEntityId = @legalEntityId) AND (@feature IS NULL OR Feature = @feature)
            GROUP BY {column} ORDER BY SUM(Cost) DESC, {column};
            """, new { from, to, agent, userId = q.UserId, legalEntityId = q.LegalEntityId, feature })).ToList();

        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        if (groupBy == "user")
        {
            var ids = rows.Select(r => long.TryParse(r.GroupKey, inv, out var id) ? id : 0).Where(id => id > 0).ToList();
            foreach (var u in await users.GetUsersAsync(ids)) labels[u.Id.ToString(inv)] = $"{u.FullName} ({u.UserName})";
        }
        else if (groupBy == "legalEntity")
        {
            foreach (var r in rows.Where(r => r.GroupKey.Length > 0))
                if (await legalEntities.GetAsync(long.Parse(r.GroupKey, inv)) is { } le) labels[r.GroupKey] = le.ShortName ?? le.LegalName;
        }
        else if (groupBy == "agent")
        {
            foreach (var a in AgentCatalog.All) labels[a.Code] = a.Name;
            labels[AgentCatalog.General] = AgentCatalog.GeneralName;
        }

        var result = rows.Select(r => new UsageReportRow(r.GroupKey, r.GroupKey.Length == 0 ? "(chưa ghi nhận)" : labels.GetValueOrDefault(r.GroupKey, r.GroupKey),
            r.Calls, r.TokensIn, r.TokensOut, r.Cost, r.Errors)).ToList();
        return new UsageReport(period, groupBy, result.Sum(r => r.Calls), result.Sum(r => r.TokensIn), result.Sum(r => r.TokensOut), result.Sum(r => r.Cost),
            result);
    }

    private sealed record UsageAggregate(string GroupKey, int Calls, long TokensIn, long TokensOut, decimal Cost, int Errors);

    // ------------------------------------------------------------------ data policy (BQ-45)

    public async Task<IReadOnlyList<DataPolicyDto>> ListDataPoliciesAsync()
    {
        if (!permissions.Has(PlatformPermissions.AiDataPolicyManage)) permissions.Ensure(PlatformPermissions.AiUsageView);
        return (await QueryAsync<DataPolicyDto>($"SELECT {PolicyColumns} FROM ai.DataPolicy WHERE IsDeleted = 0 ORDER BY DataClass, Id DESC;")).ToList();
    }

    public async Task<DataPolicyDto> CreateDataPolicyAsync(DataPolicyRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AiDataPolicyManage);
        if (!DataClasses.Contains(r.DataClass)) throw ValidationException.For("dataClass", "PUBLIC, INTERNAL, CONFIDENTIAL hoặc SECRET.");
        var residency = AiGateway.ParseConditions(r.AllowedResidency);
        if (residency.Count == 0 || residency.Any(x => !Residencies.Contains(x)))
            throw ValidationException.For("allowedResidency", "Danh sách VN, FOREIGN, SELF_HOSTED (phân cách bằng dấu phẩy).");
        if (r.PiiHandling is not ("BLOCK" or "REDACT" or "ALLOW")) throw ValidationException.For("piiHandling", "BLOCK, REDACT hoặc ALLOW.");
        if (r.ContentLogging is not ("NONE" or "REDACTED" or "FULL")) throw ValidationException.For("contentLogging", "NONE, REDACTED hoặc FULL.");
        if (r.ConversationRetentionDays is < 1 or > 3650) throw ValidationException.For("conversationRetentionDays", "1 – 3650 ngày.");
        if (r.Note is { Length: > 1000 }) throw ValidationException.For("note", "Tối đa 1000 ký tự.");
        return await Db.InTransactionAsync(async () =>
        {
            var id = await ScalarAsync<long>("""
                INSERT ai.DataPolicy (TenantId, DataClass, AllowedResidency, PiiHandling, ContentLogging, ConversationRetentionDays, Note, Status, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @DataClass, @AllowedResidency, @PiiHandling, @ContentLogging, @ConversationRetentionDays, @Note, 'DRAFT', @UserId);
                """, new
            {
                me.TenantId, r.DataClass, AllowedResidency = string.Join(',', residency.OrderBy(x => x, StringComparer.Ordinal)), r.PiiHandling,
                r.ContentLogging, r.ConversationRetentionDays, r.Note, me.UserId,
            });
            await audit.WriteAsync("CREATE", "ai.DataPolicy", id, after: r, ct: ct);
            return (await FirstAsync<DataPolicyDto>($"SELECT {PolicyColumns} FROM ai.DataPolicy WHERE Id = @id", new { id }))!;
        }, ct: ct);
    }

    /// <summary>DRAFT → PENDING_APPROVAL and workflow AI_DATA_POLICY (variant = data class). Creator and submitter cannot approve.</summary>
    public async Task SubmitDataPolicyAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AiDataPolicyManage);
        await Db.InTransactionAsync(async () =>
        {
            var p = await FirstAsync<DataPolicyDto>($"SELECT {PolicyColumns} FROM ai.DataPolicy WITH (UPDLOCK) WHERE Id = @id AND IsDeleted = 0", new { id })
                    ?? throw new NotFoundException("Chính sách dữ liệu AI", id);
            if (p.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ gửi duyệt được chính sách ở trạng thái Nháp.");
            await ExecAsync("""
                UPDATE ai.DataPolicy SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(), UpdatedBy = @UserId,
                       UpdatedAt = SYSUTCDATETIME() WHERE Id = @id AND Status = 'DRAFT';
                """, new { id, me.UserId });
            await workflow.SubmitAsync(new WorkflowSubmission(DataPolicyWorkflowHandler.DocumentType, id,
                $"Chính sách dữ liệu AI – mức {p.DataClass} ({p.AllowedResidency}, PII {p.PiiHandling})", DocumentNo: $"AI-DP-{id}",
                Variant: p.DataClass, ExcludedApproverIds: p.CreatedBy is { } c ? [c] : []), ct);
            await audit.WriteAsync("SUBMIT", "ai.DataPolicy", id, new { p.Status }, new { Status = "PENDING_APPROVAL" }, ct: ct);
        }, ct: ct);
    }

    internal const string PolicyColumns = """
        Id, DataClass, AllowedResidency, PiiHandling, ContentLogging, ConversationRetentionDays, Note, Status, CreatedBy, CreatedAt, SubmittedBy,
        SubmittedAt, ApprovedBy, ApprovedAt
        """;

    private static void Require(string? value, string field, int max)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > max) throw ValidationException.For(field, $"Bắt buộc, tối đa {max} ký tự.");
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    [GeneratedRegex("^[A-Za-z0-9_\\-]{1,100}$")] private static partial Regex SecretName();
    [GeneratedRegex("^[a-z0-9][a-z0-9.\\-_:@]{1,99}$")] private static partial Regex ModelKey();
    [GeneratedRegex("^[A-Z][A-Z0-9_]{1,49}$")] private static partial Regex ProfileCode();
    [GeneratedRegex("^[A-Z]{3}$")] private static partial Regex Currency();
    [GeneratedRegex("^20[0-9]{2}-(0[1-9]|1[0-2])$")] private static partial Regex Period();
}
