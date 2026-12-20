using LandBase.Platform.Data;
using LandBase.Platform.Identity;
using LandBase.Platform.Jobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

// LandBase.Migrator – the only component allowed to change the schema. Run it explicitly in a deployment step with the schema-owner
// account; the API never migrates on start. Settings come from environment variables (Database__MigrationConnectionString, ...)
// or --Database:... arguments; nothing secret is stored in the repository.
//   (no flag)    apply pending migrations, then install/upgrade the Hangfire job storage tables
//   --check      list pending migrations and exit 2 if any (no change)
//   --bootstrap  after migrating, create the first tenant + its administrator from Bootstrap__* settings (once; no-op if it exists).
//                The administrator must change the password at first login and has platform administration rights only.
//   --add-admin  add another administrator to an existing tenant (Bootstrap__TenantCode, Bootstrap__AdminUserName/Email/FullName/Password).
//                A tenant needs two administrators: critical role assignments are approved by a second person (05 §9 #15).
string[] flags = ["--check", "--bootstrap", "--add-admin"];
var config = new ConfigurationBuilder().AddEnvironmentVariables().AddCommandLine(args.Where(a => !flags.Contains(a)).ToArray()).Build();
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
    LandBase.Platform.Abstractions.SqlCompat.Configure(runner.LegacyMode);   // ADR-106: the bootstrap below writes with the same dialect
    logger.LogInformation("Done: {Count} migration(s) applied.", applied);
    // Hangfire job storage (ADR-009) in schema [hangfire]; idempotent, upgrades itself when the Hangfire package is upgraded.
    JobStorageSetup.Install(options.EffectiveMigrationConnectionString);
    logger.LogInformation("Job storage schema [{Schema}] is up to date.", JobStorageSetup.Schema);

    if (args.Contains("--bootstrap"))
    {
        var b = config.GetSection("Bootstrap");
        string Need(string key) => b[key] is { Length: > 0 } v ? v : throw new InvalidOperationException($"Bootstrap:{key} is not set.");
        var auth = config.GetSection(AuthOptions.Section).Get<AuthOptions>() ?? new AuthOptions();
        var created = await new TenantBootstrapper(new DbSessionFactory(options), new PasswordService(auth)).RunAsync(new TenantBootstrapper.Request(
            Need("TenantCode"), Need("TenantName"), Need("AdminUserName"), Need("AdminEmail"), Need("AdminFullName"), Need("AdminPassword")),
            options.EffectiveMigrationConnectionString);
        logger.LogInformation(created ? "Tenant {Tenant} and its administrator were created." : "Tenant {Tenant} already exists; nothing changed.",
            b["TenantCode"]);
    }
    else if (args.Contains("--add-admin"))
    {
        var b = config.GetSection("Bootstrap");
        string Need(string key) => b[key] is { Length: > 0 } v ? v : throw new InvalidOperationException($"Bootstrap:{key} is not set.");
        var auth = config.GetSection(AuthOptions.Section).Get<AuthOptions>() ?? new AuthOptions();
        var added = await new TenantBootstrapper(new DbSessionFactory(options), new PasswordService(auth)).AddAdministratorAsync(Need("TenantCode"),
            Need("AdminUserName"), Need("AdminEmail"), Need("AdminFullName"), Need("AdminPassword"), options.EffectiveMigrationConnectionString);
        logger.LogInformation(added ? "Administrator {User} was added to tenant {Tenant}." : "User {User} already exists in tenant {Tenant}; nothing changed.",
            b["AdminUserName"], b["TenantCode"]);
    }
    return 0;
}
catch (Exception ex)
{
    logger.LogError(ex, "Migration/bootstrap failed; the failing step was rolled back.");
    return 1;
}
