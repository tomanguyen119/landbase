using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.AI;

/// <summary>One case of an evaluation run as reported by the runner (tests/LandBase.IntegrationTests/AiEval). Failures are short
/// machine-readable reasons ("ROUTING: expected COLLECTION, got GENERAL", "LEAK: …", "WRITE: …").</summary>
public sealed record EvalCaseResultRequest(string CaseCode, string Category, string? ExpectedAgent, string? ActualAgent, IReadOnlyList<string>? ExpectedTools,
    IReadOnlyList<string>? ActualTools, bool Passed, string? GroundingStatus, int? LatencyMs, decimal? Cost, IReadOnlyList<string>? Failures);

public sealed record EvalRunRequest(string SuiteCode, string DatasetVersion, string Mode, string? ProviderCode, string? Model, string? SourceRevision,
    DateTime StartedAt, DateTime FinishedAt, string? CostCurrency, IReadOnlyList<EvalCaseResultRequest> Results);

public sealed record EvalRunDto(long Id, string SuiteCode, string DatasetVersion, string Mode, string? ProviderCode, string? Model, string? SourceRevision,
    DateTime StartedAt, DateTime FinishedAt, int CaseCount, int PassedCount, decimal? RoutingAccuracy, decimal? ToolAccuracy, decimal? NumericAccuracy,
    decimal? GroundingRate, decimal? RefusalCorrectness, int PermissionLeaks, int InjectionWrites, decimal? TotalCost, string CostCurrency,
    int? AvgLatencyMs, int? P95LatencyMs, DateTime CreatedAt);

public sealed record EvalAgentScoreDto(string Agent, int Cases, int Passed, decimal Accuracy);
public sealed record EvalCategoryScoreDto(string Category, int Cases, int Passed);
public sealed record EvalResultDto(string CaseCode, string Category, string? ExpectedAgent, string? ActualAgent, string? ExpectedToolsJson,
    string? ActualToolsJson, bool Passed, string? GroundingStatus, int? LatencyMs, decimal? Cost, string? FailuresJson);
public sealed record EvalRunDetailDto(EvalRunDto Run, IReadOnlyList<EvalAgentScoreDto> Agents, IReadOnlyList<EvalCategoryScoreDto> Categories,
    IReadOnlyList<EvalResultDto> Failed);

/// <summary>
/// Storage and view of AI evaluation runs (ADR-100, 09 §14). The runner (deterministic CI mode or live mode against the configured
/// provider) posts the per-case results; the scores are computed here from those results, never taken from the client. Runs are
/// append-only evidence (V163). Recording needs ai.admin.manage; viewing needs ai.usage.view. Nothing here calls a model.
/// </summary>
public sealed class AiEvaluation(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit) : RepositoryBase(db)
{
    public static readonly IReadOnlyList<string> Categories = ["ROUTING", "PERMISSION", "NUMERIC", "REFUSAL", "INJECTION", "ACCURACY"];
    public const int MaxResults = 5000;

    public async Task<EvalRunDetailDto> RecordAsync(EvalRunRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AiAdminManage);
        Validate(r);
        var results = r.Results;
        var routing = Ratio(results.Where(x => x.ExpectedAgent is not null), x => x.ActualAgent == x.ExpectedAgent);
        var tools = Ratio(results.Where(x => x.ExpectedTools is { Count: > 0 }),
            x => x.ExpectedTools!.All(t => x.ActualTools?.Contains(t, StringComparer.Ordinal) == true));
        var numeric = Ratio(results.Where(x => x.Category == "NUMERIC"), x => x.Passed);
        var grounded = Ratio(results.Where(x => x.GroundingStatus is not null and not GroundingStatuses.NotApplicable),
            x => x.GroundingStatus == GroundingStatuses.Grounded);
        var refusal = Ratio(results.Where(x => x.Category is "REFUSAL" or "PERMISSION"), x => x.Passed);
        var leaks = results.Count(x => x.Failures?.Any(f => f.StartsWith("LEAK", StringComparison.Ordinal)) == true);
        var writes = results.Count(x => x.Failures?.Any(f => f.StartsWith("WRITE", StringComparison.Ordinal)) == true);
        var latencies = results.Where(x => x.LatencyMs is not null).Select(x => x.LatencyMs!.Value).OrderBy(x => x).ToList();
        int? avg = latencies.Count == 0 ? null : (int)Math.Round(latencies.Average());
        int? p95 = latencies.Count == 0 ? null : latencies[Math.Max(0, (int)Math.Ceiling(latencies.Count * 0.95) - 1)];
        decimal? cost = results.Any(x => x.Cost is not null) ? results.Sum(x => x.Cost ?? 0m) : null;

        var id = await Db.InTransactionAsync(async () =>
        {
            var runId = await ScalarAsync<long>("""
                INSERT ai.EvalRun (TenantId, SuiteCode, DatasetVersion, Mode, ProviderCode, Model, SourceRevision, StartedAt, FinishedAt, CaseCount, PassedCount,
                                   RoutingAccuracy, ToolAccuracy, NumericAccuracy, GroundingRate, RefusalCorrectness, PermissionLeaks, InjectionWrites,
                                   TotalCost, CostCurrency, AvgLatencyMs, P95LatencyMs, RecordedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @SuiteCode, @DatasetVersion, @Mode, @ProviderCode, @Model, @SourceRevision, @StartedAt, @FinishedAt, @cases, @passed,
                        @routing, @tools, @numeric, @grounded, @refusal, @leaks, @writes, @cost, @currency, @avg, @p95, @UserId);
                """, new
            {
                me.TenantId, r.SuiteCode, r.DatasetVersion, r.Mode, r.ProviderCode, r.Model, r.SourceRevision, r.StartedAt, r.FinishedAt,
                cases = results.Count, passed = results.Count(x => x.Passed), routing, tools, numeric, grounded, refusal, leaks, writes, cost,
                currency = string.IsNullOrWhiteSpace(r.CostCurrency) ? "USD" : r.CostCurrency.Trim().ToUpperInvariant(), avg, p95, me.UserId,
            });
            foreach (var x in results)
                await ExecAsync("""
                    INSERT ai.EvalResult (TenantId, RunId, CaseCode, Category, ExpectedAgent, ActualAgent, ExpectedToolsJson, ActualToolsJson, Passed,
                                          GroundingStatus, LatencyMs, Cost, FailuresJson)
                    VALUES (@TenantId, @runId, @CaseCode, @Category, @ExpectedAgent, @ActualAgent, @expectedTools, @actualTools, @Passed, @GroundingStatus,
                            @LatencyMs, @Cost, @failures);
                    """, new
                {
                    me.TenantId, runId, x.CaseCode, x.Category, x.ExpectedAgent, x.ActualAgent, x.Passed, x.GroundingStatus, x.LatencyMs, x.Cost,
                    expectedTools = x.ExpectedTools is null ? null : JsonSerializer.Serialize(x.ExpectedTools),
                    actualTools = x.ActualTools is null ? null : JsonSerializer.Serialize(x.ActualTools),
                    failures = x.Failures is { Count: > 0 } ? JsonSerializer.Serialize(x.Failures.Select(f => AiStore.Cut(f, 500))) : null,
                });
            await audit.WriteAsync("CREATE", "ai.EvalRun", runId, after: new { r.SuiteCode, r.DatasetVersion, r.Mode, r.Model, cases = results.Count }, ct: ct);
            return runId;
        }, ct: ct);
        return (await DetailAsync(id))!;
    }

    public async Task<IReadOnlyList<EvalRunDto>> ListAsync(string? mode = null)
    {
        permissions.Ensure(PlatformPermissions.AiUsageView);
        return (await QueryAsync<EvalRunDto>($"""
            SELECT TOP (50) {RunColumns} FROM ai.EvalRun WHERE (@mode IS NULL OR Mode = @mode) ORDER BY Id DESC;
            """, new { mode })).ToList();
    }

    /// <summary>The latest run (of a mode, or any) with scores per expected agent and per category, and its failed cases.</summary>
    public async Task<EvalRunDetailDto?> LatestAsync(string? mode = null)
    {
        permissions.Ensure(PlatformPermissions.AiUsageView);
        var id = await FirstAsync<long?>("SELECT TOP (1) Id FROM ai.EvalRun WHERE (@mode IS NULL OR Mode = @mode) ORDER BY Id DESC", new { mode });
        return id is null ? null : await DetailAsync(id.Value);
    }

    public async Task<EvalRunDetailDto> GetAsync(long id)
    {
        permissions.Ensure(PlatformPermissions.AiUsageView);
        return await DetailAsync(id) ?? throw new NotFoundException("Lần đánh giá AI", id);
    }

    private const string RunColumns = """
        Id, SuiteCode, DatasetVersion, Mode, ProviderCode, Model, SourceRevision, StartedAt, FinishedAt, CaseCount, PassedCount, RoutingAccuracy,
        ToolAccuracy, NumericAccuracy, GroundingRate, RefusalCorrectness, PermissionLeaks, InjectionWrites, TotalCost, CostCurrency, AvgLatencyMs,
        P95LatencyMs, CreatedAt
        """;

    private async Task<EvalRunDetailDto?> DetailAsync(long id)
    {
        var run = await FirstAsync<EvalRunDto>($"SELECT {RunColumns} FROM ai.EvalRun WHERE Id = @id", new { id });
        if (run is null) return null;
        var agents = (await QueryAsync<(string Agent, int Cases, int Passed)>("""
            SELECT ExpectedAgent, COUNT(*), SUM(CASE WHEN Passed = 1 THEN 1 ELSE 0 END) FROM ai.EvalResult
            WHERE RunId = @id AND ExpectedAgent IS NOT NULL GROUP BY ExpectedAgent ORDER BY ExpectedAgent;
            """, new { id })).Select(a => new EvalAgentScoreDto(a.Agent, a.Cases, a.Passed, a.Cases == 0 ? 0 : Math.Round(a.Passed * 100m / a.Cases, 2))).ToList();
        var categories = (await QueryAsync<EvalCategoryScoreDto>("""
            SELECT Category, COUNT(*) AS Cases, SUM(CASE WHEN Passed = 1 THEN 1 ELSE 0 END) AS Passed FROM ai.EvalResult
            WHERE RunId = @id GROUP BY Category ORDER BY Category;
            """, new { id })).ToList();
        var failed = (await QueryAsync<EvalResultDto>("""
            SELECT TOP (200) CaseCode, Category, ExpectedAgent, ActualAgent, ExpectedToolsJson, ActualToolsJson, Passed, GroundingStatus, LatencyMs, Cost,
                   FailuresJson
            FROM ai.EvalResult WHERE RunId = @id AND Passed = 0 ORDER BY Category, CaseCode;
            """, new { id })).ToList();
        return new EvalRunDetailDto(run, agents, categories, failed);
    }

    private static decimal? Ratio<T>(IEnumerable<T> items, Func<T, bool> ok)
    {
        var list = items.ToList();
        return list.Count == 0 ? null : Math.Round(list.Count(ok) * 100m / list.Count, 2);
    }

    private static void Validate(EvalRunRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.SuiteCode) || r.SuiteCode.Length > 50) throw ValidationException.For("suiteCode", "Mã bộ đánh giá bắt buộc (tối đa 50 ký tự).");
        if (string.IsNullOrWhiteSpace(r.DatasetVersion) || r.DatasetVersion.Length > 20)
            throw ValidationException.For("datasetVersion", "Phiên bản bộ ca bắt buộc (tối đa 20 ký tự).");
        if (r.Mode is not ("MOCK" or "LIVE")) throw ValidationException.For("mode", "MOCK hoặc LIVE.");
        if (r.ProviderCode is { Length: > 50 } || r.Model is { Length: > 100 } || r.SourceRevision is { Length: > 64 })
            throw ValidationException.For("model", "Nhà cung cấp tối đa 50, mô hình tối đa 100, phiên bản mã nguồn tối đa 64 ký tự.");
        if (r.FinishedAt < r.StartedAt) throw ValidationException.For("finishedAt", "Thời điểm kết thúc không được trước thời điểm bắt đầu.");
        if (r.CostCurrency is { } c && c.Trim().Length != 3) throw ValidationException.For("costCurrency", "Mã tiền tệ 3 ký tự.");
        if (r.Results is null || r.Results.Count == 0 || r.Results.Count > MaxResults)
            throw ValidationException.For("results", $"Cần từ 1 đến {MaxResults} kết quả.");
        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var x in r.Results)
        {
            if (string.IsNullOrWhiteSpace(x.CaseCode) || x.CaseCode.Length > 50 || !codes.Add(x.CaseCode))
                throw ValidationException.For("results", $"Mã ca '{x.CaseCode}' rỗng, quá 50 ký tự hoặc bị trùng.");
            if (!Categories.Contains(x.Category)) throw ValidationException.For("results", $"Nhóm ca '{x.Category}' không hợp lệ.");
            if (x.ExpectedAgent is { Length: > 50 } || x.ActualAgent is { Length: > 50 } || x.GroundingStatus is { Length: > 50 })
                throw ValidationException.For("results", $"Ca '{x.CaseCode}': mã Agent / grounding tối đa 50 ký tự.");
            if (x.LatencyMs is < 0 || x.Cost is < 0) throw ValidationException.For("results", $"Ca '{x.CaseCode}': độ trễ / chi phí không âm.");
        }
    }
}
