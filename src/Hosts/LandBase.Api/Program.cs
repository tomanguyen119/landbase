using LandBase.Api;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Integration;
using LandBase.Platform.Rules;
using LandBase.SharedKernel;

var builder = WebApplication.CreateBuilder(args);

// Configuration comes from appsettings (non-secret) + environment variables / secret store (Database__ConnectionString, ...).
// Nothing secret is committed; a missing connection string stops start-up (fail fast).
var dbOptions = builder.Configuration.GetSection(DatabaseOptions.Section).Get<DatabaseOptions>() ?? new DatabaseOptions();
builder.Services.AddLandBaseData(dbOptions);
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton<IModuleRegistry>(LandBaseModules.Build());
builder.Services.AddScoped<IPermissionChecker, DenyAllPermissionChecker>(); // replaced by Platform.Authorization (F5)
builder.Services.AddLandBaseRules();
builder.Services.AddLandBaseOutbox();
builder.Services.AddExceptionHandler<AppExceptionHandler>();
builder.Services.AddProblemDetails();

var app = builder.Build();
app.UseExceptionHandler();

// Liveness: the process answers. Readiness: the database answers with the runtime account and that account is not over-privileged.
app.MapGet("/health/live", () => Results.Ok(new { status = "live" }));
app.MapGet("/health/ready", async (IServiceProvider sp, CancellationToken ct) =>
{
    var runner = new MigrationRunner(dbOptions, sp.GetRequiredService<ILogger<MigrationRunner>>());
    var issues = await runner.CheckRuntimePrivilegesAsync(ct);
    return issues.Count == 0
        ? Results.Ok(new { status = "ready" })
        : Results.Json(new { status = "misconfigured", reason = "Runtime database account has excessive privileges", roles = issues },
            statusCode: StatusCodes.Status503ServiceUnavailable);
});

// Rule definitions declared in code are synchronised at start-up (definitions only; values are configured and approved by people).
await using (var scope = app.Services.CreateAsyncScope())
{
    scope.ServiceProvider.GetRequiredService<ScopedDataContextAccessor>().Set(DataContext.System(correlationId: "startup"));
    await scope.ServiceProvider.GetRequiredService<RuleDefinitionRegistrar>().SyncAsync();
}

app.Run();

public partial class Program;
