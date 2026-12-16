using LandBase.Platform.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

// LandBase.Migrator – the only component allowed to change the schema. Run it explicitly in a deployment step with the schema-owner
// account; the API never migrates on start. Settings come from environment variables (Database__MigrationConnectionString, ...)
// or --Database:... arguments; nothing secret is stored in the repository.
//   --check   list pending migrations and exit 2 if any (no change)
var config = new ConfigurationBuilder().AddEnvironmentVariables().AddCommandLine(args.Where(a => a != "--check").ToArray()).Build();
var options = config.GetSection(DatabaseOptions.Section).Get<DatabaseOptions>() ?? new DatabaseOptions();
using var loggerFactory = LoggerFactory.Create(b => b.AddSimpleConsole(o => o.SingleLine = true));
var logger = loggerFactory.CreateLogger("Migrator");

if (string.IsNullOrWhiteSpace(options.EffectiveMigrationConnectionString))
{
    logger.LogError("Database:MigrationConnectionString (or Database:ConnectionString) is not set.");
    return 1;
}

var runner = new MigrationRunner(options, loggerFactory.CreateLogger<MigrationRunner>());
try
{
    if (args.Contains("--check"))
    {
        var pending = await runner.PendingAsync();
        foreach (var p in pending) logger.LogInformation("Pending: {Script}", p);
        return pending.Count == 0 ? 0 : 2;
    }
    var applied = await runner.RunAsync();
    logger.LogInformation("Done: {Count} migration(s) applied.", applied);
    return 0;
}
catch (Exception ex)
{
    logger.LogError(ex, "Migration failed; the failing script was rolled back.");
    return 1;
}
