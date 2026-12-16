using System.Data;
using LandBase.Platform.Abstractions;
using Microsoft.Data.SqlClient;

namespace LandBase.Platform.Data;

/// <summary>
/// One SQL connection per scope. Right after opening, the data context is written to SESSION_CONTEXT with @read_only = 1, so no code
/// running later on the same session (including injected SQL) can change the tenant / legal entities seen by row-level security.
/// Pooled connections are reset by sp_reset_connection, which clears SESSION_CONTEXT (verified by integration test T-RLS-05).
/// </summary>
public sealed class DbSession(DatabaseOptions options, IDataContextAccessor contextAccessor) : IDbSession, IAsyncDisposable, IDisposable
{
    private SqlConnection? _connection;
    private SqlTransaction? _transaction;

    public IDbConnection Connection
    {
        get
        {
            if (_connection is null)
            {
                var conn = new SqlConnection(options.ConnectionString);
                conn.Open();
                try { SessionContextWriter.Apply(conn, contextAccessor.Current); }
                catch { conn.Dispose(); throw; }
                _connection = conn;
            }
            return _connection;
        }
    }

    public IDbTransaction? Transaction => _transaction;

    /// <summary>The data context this session writes to SESSION_CONTEXT.</summary>
    public DataContext Context => contextAccessor.Current;

    public async Task<T> InTransactionAsync<T>(Func<Task<T>> work, IsolationLevel isolation = IsolationLevel.ReadCommitted, CancellationToken ct = default)
    {
        if (_transaction is not null) return await work();
        _ = Connection;
        _transaction = (SqlTransaction)await _connection!.BeginTransactionAsync(isolation, ct);
        try
        {
            var result = await work();
            await _transaction.CommitAsync(ct);
            return result;
        }
        catch
        {
            try { await _transaction.RollbackAsync(CancellationToken.None); } catch (InvalidOperationException) { /* already rolled back by server */ }
            throw;
        }
        finally
        {
            await _transaction.DisposeAsync();
            _transaction = null;
        }
    }

    public Task InTransactionAsync(Func<Task> work, IsolationLevel isolation = IsolationLevel.ReadCommitted, CancellationToken ct = default) =>
        InTransactionAsync(async () => { await work(); return true; }, isolation, ct);

    public void Dispose()
    {
        _transaction?.Dispose();
        _connection?.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (_transaction is not null) await _transaction.DisposeAsync();
        if (_connection is not null) await _connection.DisposeAsync();
    }
}

public static class SessionContextWriter
{
    private const string Sql = """
        EXEC sys.sp_set_session_context @key = N'TenantId',       @value = @TenantId,       @read_only = 1;
        EXEC sys.sp_set_session_context @key = N'LegalEntityIds', @value = @LegalEntityIds, @read_only = 1;
        EXEC sys.sp_set_session_context @key = N'UserId',         @value = @UserId,         @read_only = 1;
        EXEC sys.sp_set_session_context @key = N'IsSystem',       @value = @IsSystem,       @read_only = 1;
        EXEC sys.sp_set_session_context @key = N'CorrelationId',  @value = @CorrelationId,  @read_only = 1;
        """;

    public static void Apply(SqlConnection connection, DataContext ctx)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = Sql;
        cmd.Parameters.Add(new SqlParameter("@TenantId", SqlDbType.BigInt) { Value = (object?)ctx.TenantId ?? DBNull.Value });
        cmd.Parameters.Add(new SqlParameter("@LegalEntityIds", SqlDbType.NVarChar, 4000)
            { Value = ctx.LegalEntityIds.Count == 0 ? DBNull.Value : ctx.LegalEntityIdsCsv });
        cmd.Parameters.Add(new SqlParameter("@UserId", SqlDbType.BigInt) { Value = (object?)ctx.UserId ?? DBNull.Value });
        cmd.Parameters.Add(new SqlParameter("@IsSystem", SqlDbType.Bit) { Value = ctx.IsSystem });
        cmd.Parameters.Add(new SqlParameter("@CorrelationId", SqlDbType.NVarChar, 64) { Value = (object?)ctx.CorrelationId ?? DBNull.Value });
        cmd.ExecuteNonQuery();
    }
}
