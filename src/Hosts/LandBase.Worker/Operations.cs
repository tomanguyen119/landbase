using System.Diagnostics.Metrics;
using Dapper;
using Hangfire;
using LandBase.Platform.Data;
using LandBase.Platform.Jobs;
using Microsoft.Data.SqlClient;
using Prometheus;

/// <summary>
/// Worker operations (ADR-101). The Worker has no HTTP API, so:
/// - "--healthcheck" (container HEALTHCHECK) passes when this container's Hangfire server sent a heartbeat in the last 2 minutes – proof that
///   the process runs, reaches the database with its own login and is processing; it needs no open port;
/// - Metrics:Port &gt; 0 starts a Prometheus listener (process / .NET metrics, landbase_job_runs / landbase_job_duration_seconds from the job runner,
///   and Hangfire queue gauges read at scrape time). The port is internal to the container network; it is never published.
/// </summary>
internal static class WorkerOperations
{
    public static async Task<int> HealthCheckAsync(IConfiguration configuration)
    {
        var db = configuration.GetSection(DatabaseOptions.Section).Get<DatabaseOptions>() ?? new DatabaseOptions();
        try
        {
            await using var conn = new SqlConnection(db.ConnectionString);
            var alive = await conn.ExecuteScalarAsync<int>(
                $"SELECT COUNT(*) FROM [{JobStorageSetup.Schema}].[Server] WHERE Id LIKE @prefix AND LastHeartbeat > DATEADD(SECOND, -120, SYSUTCDATETIME())",
                new { prefix = $"landbase-worker:{Environment.MachineName}:%" }, commandTimeout: 8);
            return alive > 0 ? 0 : 1;
        }
        catch (Exception) { return 1; }
    }

    public static void AddWorkerMetrics(this IServiceCollection services, IConfiguration configuration, bool jobServer)
    {
        var port = configuration.GetValue("Metrics:Port", 0);
        if (port <= 0) return;
        services.AddMetricServer(o => o.Port = (ushort)port);
        if (!jobServer) return;
        services.AddSingleton(JobMeterBridge.Start());
        var jobs = Metrics.CreateGauge("landbase_hangfire_jobs", "Hangfire jobs by state (read from job storage at scrape time).", "state");
        var servers = Metrics.CreateGauge("landbase_hangfire_servers", "Hangfire servers with a recent heartbeat.");
        Metrics.DefaultRegistry.AddBeforeCollectCallback(() =>
        {
            try
            {
                var s = JobStorage.Current.GetMonitoringApi().GetStatistics();
                jobs.WithLabels("enqueued").Set(s.Enqueued);
                jobs.WithLabels("scheduled").Set(s.Scheduled);
                jobs.WithLabels("processing").Set(s.Processing);
                jobs.WithLabels("failed").Set(s.Failed);
                servers.Set(s.Servers);
            }
            catch (Exception) { servers.Set(0); }   // storage unreachable: the "no worker" alert fires
        });
    }
}

/// <summary>
/// Copies the job runner's System.Diagnostics.Metrics instruments (meter "LandBase.Jobs") into Prometheus series. An explicit listener is used
/// because the Prometheus library's automatic meter adapter did not export these instruments in testing (ADR-101).
/// </summary>
internal sealed class JobMeterBridge : IDisposable
{
    private readonly MeterListener _listener = new();

    public static JobMeterBridge Start()
    {
        var runs = Prometheus.Metrics.CreateCounter("landbase_job_runs_total", "Scheduled job runs by job and outcome.", "job", "outcome");
        var duration = Prometheus.Metrics.CreateHistogram("landbase_job_duration_seconds", "Scheduled job run time.",
            new Prometheus.HistogramConfiguration { LabelNames = ["job", "outcome"], Buckets = Prometheus.Histogram.ExponentialBuckets(0.01, 4, 9) });
        var bridge = new JobMeterBridge();
        bridge._listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == "LandBase.Jobs") listener.EnableMeasurementEvents(instrument);
        };
        bridge._listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            if (instrument.Name == "landbase_job_runs") runs.WithLabels(Tag(tags, "job"), Tag(tags, "outcome")).Inc(value);
        });
        bridge._listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
        {
            if (instrument.Name == "landbase_job_duration_seconds") duration.WithLabels(Tag(tags, "job"), Tag(tags, "outcome")).Observe(value);
        });
        bridge._listener.Start();
        return bridge;
    }

    private static string Tag(ReadOnlySpan<KeyValuePair<string, object?>> tags, string name)
    {
        foreach (var t in tags) if (t.Key == name) return t.Value?.ToString() ?? "";
        return "";
    }

    public void Dispose() => _listener.Dispose();
}
