using Dapper;
using LandBase.Modules.Agency;
using LandBase.Modules.Project;
using LandBase.Modules.Property;
using LandBase.Modules.Collection;
using LandBase.Modules.Crm;
using LandBase.Modules.Legal;
using LandBase.Modules.Sales;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Identity;
using LandBase.Platform.Integration;
using LandBase.Platform.Jobs;
using LandBase.Platform.Notifications;
using LandBase.Platform.Rules;
using LandBase.Platform.Workflow;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

// LandBase.Worker – background jobs (ADR-009). No HTTP endpoint. It connects with the Worker login, which is a member of landbase_system
// (cross-tenant infrastructure work under RLS, V004/V100) and the only login that can use the [hangfire] schema (V103).
// Settings: Database__ConnectionString (Worker login), Outbox__*, Jobs__WorkerCount. Nothing secret in the repository.
//   (no flag)        run the job server
//   --run <job-id>   run one registered job once and exit (operators, smoke tests)
//   --healthcheck    container HEALTHCHECK: exit 0 when this container's job server has a recent heartbeat (ADR-101)
// ADR-107: as a Windows Service the working directory is System32 – use the program folder as content root.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args.Where(a => a is not ("--run" or "--healthcheck")).ToArray(),
    ContentRootPath = Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : null,
});
// ADR-107: secrets file and JSON log files (off unless configured); Windows Service lifetime + Event Log when started by the SCM (no-op otherwise).
LandBase.Hosting.OnPremHosting.AddSecretsFile(builder.Configuration);
LandBase.Hosting.OnPremHosting.AddJsonFileLogging(builder.Logging, builder.Configuration, "worker");
builder.Services.AddWindowsService(o => o.ServiceName = builder.Configuration["Hosting:ServiceName"] is { Length: > 0 } n ? n : "LandCoreWorker");
if (args.Contains("--healthcheck")) return await WorkerOperations.HealthCheckAsync(builder.Configuration);
var dbOptions = builder.Configuration.GetSection(DatabaseOptions.Section).Get<DatabaseOptions>() ?? new DatabaseOptions();
var runOnce = Array.IndexOf(args, "--run") is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;

builder.Services.AddLandBaseData(dbOptions);
// ADR-106: SQL Server 2014 statements when the database needs them (Database:SqlCompatibility = auto | legacy | modern).
SqlCompatDetector.Configure(dbOptions);
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddLandBaseUserDirectory();
builder.Services.AddLandBaseNotifications();
builder.Services.AddLandBaseEmail(builder.Configuration.GetSection(EmailOptions.Section).Get<EmailOptions>() ?? new EmailOptions());
builder.Services.AddLandBaseOutboxDispatcher(builder.Configuration.GetSection(OutboxOptions.Section).Get<OutboxOptions>());
builder.Services.AddLandBaseWorkflowJobs();
// LD-001: a job that closes a document withdraws its pending approval (expired hold) – the withdrawal only, not the whole engine.
builder.Services.AddLandBaseWorkflowWithdrawal();
builder.Services.AddLandBaseOutbox();
// Jobs act as the system, never as a user: any permission check of a user command fails closed.
builder.Services.AddScoped<IPermissionChecker, SystemActorPermissions>();
builder.Services.AddProjectDirectory();
builder.Services.AddPropertyJobs();
builder.Services.AddSalesJobs();
builder.Services.AddCollectionJobs();
builder.Services.AddAgencyJobs();
// ADR-115: legal document expiry alerts (recipients by permission: the reverse permission directory).
builder.Services.AddScoped<IPermissionDirectory, LandBase.Platform.Authorization.PermissionDirectory>();
builder.Services.AddLegalJobs();
// ADR-095: the commission jobs read the business's approved settings (read-only resolution; approval stays in the API).
builder.Services.AddScoped<IBusinessRules, BusinessRuleService>();
// LD-007 (b): CRM closes the opportunity of a signed contract as WON (outbox subscriber of Contract.Signed).
builder.Services.AddCrmJobs();
if (runOnce is null)
    builder.Services.AddLandBaseJobServer(dbOptions.ConnectionString, builder.Configuration.GetValue("Jobs:WorkerCount", 4));
else
    builder.Services.AddSingleton<ScheduledJobRunner>();

// ADR-101: Prometheus metrics on Metrics:Port (internal network only; 0 = off).
builder.Services.AddWorkerMetrics(builder.Configuration, jobServer: runOnce is null);

var host = builder.Build();

// Fail fast when the login cannot do cross-tenant work: jobs would silently see no rows under RLS.
await using (var conn = new SqlConnection(dbOptions.ConnectionString))
{
    if (await conn.ExecuteScalarAsync<int>("SELECT ISNULL(IS_ROLEMEMBER('landbase_system'), 0)") != 1)
        throw new InvalidOperationException("The Worker database user must be a member of landbase_system (Database:SystemUser in LandBase.Migrator).");
}

if (runOnce is not null)
{
    var summary = await host.Services.GetRequiredService<ScheduledJobRunner>().RunNowAsync(runOnce);
    Console.WriteLine($"{runOnce}: {summary}");
    return 0;
}

JobsServiceCollectionExtensions.SyncRecurringJobs(host.Services);
await host.RunAsync();
return 0;

/// <summary>The Worker has no user: a service asking for a user permission is refused (status changes by EVENT/JOB do not ask).</summary>
internal sealed class SystemActorPermissions : IPermissionChecker
{
    public bool Has(string permissionCode) => false;
    public void Ensure(string permissionCode) => throw new ForbiddenException("Tác vụ nền không thực hiện lệnh cần quyền người dùng.");
}
