using System.Diagnostics;
using Hangfire;
using Hangfire.SqlServer;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LandBase.Platform.Jobs;

public static class JobStorageSetup
{
    public const string Schema = "hangfire";

    /// <summary>
    /// Installs / upgrades the Hangfire tables in schema [hangfire] with the schema-owner connection (LandBase.Migrator only).
    /// Hangfire is configured never to create objects at run time, so the Worker login needs data access only (V103).
    /// </summary>
    public static void Install(string migrationConnectionString)
    {
        using var conn = new SqlConnection(migrationConnectionString);
        conn.Open();
        SqlServerObjectsInstaller.Install(conn, Schema, enableHeavyMigrations: false);
    }

    public static SqlServerStorageOptions StorageOptions() => new()
    {
        SchemaName = Schema,
        PrepareSchemaIfNecessary = false,
        QueuePollInterval = TimeSpan.Zero,
        CommandBatchMaxTimeout = TimeSpan.FromMinutes(5),
        SlidingInvisibilityTimeout = TimeSpan.FromMinutes(5),
        UseRecommendedIsolationLevel = true,
        DisableGlobalLocks = true,
    };
}

/// <summary>
/// Entry point Hangfire calls for every recurring job: opens a fresh scope with a system data context (no tenant), resolves the registered
/// <see cref="IScheduledJob"/> and runs it. The per-job distributed lock prevents two Workers from running the same job at once;
/// a failed run is not retried by Hangfire (the next scheduled run picks the work up again, jobs are idempotent).
/// </summary>
public sealed class ScheduledJobRunner(IServiceScopeFactory scopes, IEnumerable<ScheduledJobRegistration> registrations, ILogger<ScheduledJobRunner> logger)
{
    // ADR-101: run counts and durations per job and outcome (System.Diagnostics.Metrics; exported by the Worker's /metrics when Metrics:Port is set).
    private static readonly System.Diagnostics.Metrics.Meter Meter = new("LandBase.Jobs");
    private static readonly System.Diagnostics.Metrics.Counter<long> Runs = Meter.CreateCounter<long>("landbase_job_runs", description: "Scheduled job runs by job and outcome.");
    private static readonly System.Diagnostics.Metrics.Histogram<double> Duration = Meter.CreateHistogram<double>("landbase_job_duration_seconds", "s",
        "Scheduled job run time.");

    [DisableConcurrentExecution(timeoutInSeconds: 10 * 60)]
    [AutomaticRetry(Attempts = 0, LogEvents = true, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public Task RunAsync(string jobId, CancellationToken ct) => RunNowAsync(jobId, ct);

    /// <summary>Runs a registered job once, synchronously (also used by tests and by operators through the Worker CLI).</summary>
    public async Task<string> RunNowAsync(string jobId, CancellationToken ct = default)
    {
        var reg = registrations.SingleOrDefault(r => r.JobId == jobId) ?? throw new InvalidOperationException($"Unknown job '{jobId}'.");
        var correlationId = $"job:{jobId}:{Guid.NewGuid():N}";
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopedDataContextAccessor>().Set(DataContext.System(correlationId: correlationId));
        var job = (IScheduledJob)scope.ServiceProvider.GetRequiredService(reg.JobType);
        var sw = Stopwatch.StartNew();
        try
        {
            var summary = await job.RunAsync(ct);
            Record(jobId, "success", sw);
            logger.LogInformation("Job {JobId} done in {Ms} ms: {Summary} ({CorrelationId})", jobId, sw.ElapsedMilliseconds, summary, correlationId);
            return summary;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Record(jobId, "failure", sw);
            logger.LogError(ex, "Job {JobId} failed after {Ms} ms ({CorrelationId})", jobId, sw.ElapsedMilliseconds, correlationId);
            throw;
        }
    }

    private static void Record(string jobId, string outcome, Stopwatch sw)
    {
        var tags = new[] { new KeyValuePair<string, object?>("job", jobId), new KeyValuePair<string, object?>("outcome", outcome) };
        Runs.Add(1, tags);
        Duration.Record(sw.Elapsed.TotalSeconds, tags);
    }
}

public static class JobsServiceCollectionExtensions
{
    /// <summary>Hangfire client + server on SQL Server (Worker host only). <paramref name="connectionString"/> is the Worker (system) login.</summary>
    public static IServiceCollection AddLandBaseJobServer(this IServiceCollection services, string connectionString, int workerCount = 4)
    {
        services.AddSingleton<ScheduledJobRunner>();
        services.AddHangfire(c => c
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseSqlServerStorage(() => new SqlConnection(connectionString), JobStorageSetup.StorageOptions()));
        services.AddHangfireServer(o =>
        {
            o.WorkerCount = Math.Clamp(workerCount, 1, 32);
            o.ServerName = $"landbase-worker:{Environment.MachineName}:{Environment.ProcessId}";
        });
        return services;
    }

    /// <summary>Creates / updates the recurring schedule of every registered job and removes schedules of jobs no longer registered.</summary>
    public static void SyncRecurringJobs(IServiceProvider sp)
    {
        var manager = sp.GetRequiredService<IRecurringJobManager>();
        var regs = sp.GetServices<ScheduledJobRegistration>().ToList();
        foreach (var dup in regs.GroupBy(r => r.JobId).Where(g => g.Count() > 1))
            throw new InvalidOperationException($"Job {dup.Key} is registered twice.");
        foreach (var r in regs)
            manager.AddOrUpdate<ScheduledJobRunner>(r.JobId, x => x.RunAsync(r.JobId, CancellationToken.None), r.Cron,
                new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
        using var conn = sp.GetRequiredService<Hangfire.JobStorage>().GetConnection();
        foreach (var existing in Hangfire.Storage.StorageConnectionExtensions.GetRecurringJobs(conn).Select(j => j.Id))
            if (regs.All(r => r.JobId != existing)) manager.RemoveIfExists(existing);
    }
}
