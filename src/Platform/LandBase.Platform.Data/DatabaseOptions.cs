namespace LandBase.Platform.Data;

public sealed class DatabaseOptions
{
    public const string Section = "Database";

    /// <summary>Runtime account (role landbase_runtime): data access only, never db_owner / sysadmin in production.</summary>
    public string ConnectionString { get; set; } = "";
    /// <summary>Schema owner used only by the migrator (LandBase.Migrator). Migrations never run on application start (fixes ConBase SEC-03).</summary>
    public string? MigrationConnectionString { get; set; }
    /// <summary>Database user of the runtime login; the migrator maps it into the database and adds it to landbase_runtime.</summary>
    public string? RuntimeUser { get; set; }
    /// <summary>Database user of the Worker login; added to landbase_runtime and landbase_system (cross-tenant infrastructure jobs).</summary>
    public string? SystemUser { get; set; }
    public int CommandTimeoutSeconds { get; set; } = 30;
    /// <summary>ADR-106: auto (default) | legacy (SQL Server 2014 statements and view-based row-level security) | modern (SQL Server 2016+).
    /// Auto picks legacy below SQL Server 2016 / compatibility level 130 or on a database migrated in legacy mode (SqlCompatDetector).</summary>
    public string? SqlCompatibility { get; set; }

    public string EffectiveMigrationConnectionString =>
        string.IsNullOrWhiteSpace(MigrationConnectionString) ? ConnectionString : MigrationConnectionString;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
            throw new InvalidOperationException("Database:ConnectionString is not configured (set it through environment variables or a secret store, never in source).");
    }
}
