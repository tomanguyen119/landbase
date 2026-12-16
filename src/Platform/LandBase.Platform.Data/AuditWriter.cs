using System.Text.Json;
using LandBase.Platform.Abstractions;

namespace LandBase.Platform.Data;

/// <summary>Writes core.AuditLog in the current transaction (append-only: the runtime role cannot UPDATE/DELETE it, V100).</summary>
public sealed class AuditWriter(IDbSession db, IDataContextAccessor ctx) : RepositoryBase(db), IAuditLog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task WriteAsync(string action, string entityName, long? entityId, object? before = null, object? after = null, long? legalEntityId = null,
        CancellationToken ct = default)
    {
        var c = ctx.Current;
        if (c.TenantId is null) throw new InvalidOperationException("Audit needs a tenant in the data context.");
        return ExecAsync("""
            INSERT core.AuditLog (TenantId, LegalEntityId, UserId, Action, EntityName, EntityId, BeforeJson, AfterJson, CorrelationId)
            VALUES (@TenantId, @LegalEntityId, @UserId, @Action, @EntityName, @EntityId, @Before, @After, @CorrelationId);
            """, new
        {
            c.TenantId, LegalEntityId = legalEntityId, c.UserId, Action = action, EntityName = entityName, EntityId = entityId,
            Before = before is null ? null : JsonSerializer.Serialize(before, Json),
            After = after is null ? null : JsonSerializer.Serialize(after, Json), c.CorrelationId,
        });
    }
}

/// <summary>
/// Opens a separate session with an explicit data context – for identity and grant lookups that run before (or beside) the request's
/// own context, e.g. reading the user's legal entities to build that context.
/// </summary>
public sealed class DbSessionFactory(DatabaseOptions options)
{
    public DbSession Open(DataContext context, string? connectionString = null)
    {
        var accessor = new ScopedDataContextAccessor();
        accessor.Set(context);
        var opts = connectionString is null ? options : new DatabaseOptions { ConnectionString = connectionString, CommandTimeoutSeconds = options.CommandTimeoutSeconds };
        return new DbSession(opts, accessor);
    }
}
