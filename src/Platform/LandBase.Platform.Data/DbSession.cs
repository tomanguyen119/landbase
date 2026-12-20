using System.Data;
using LandBase.Platform.Abstractions;
using Microsoft.Data.SqlClient;

namespace LandBase.Platform.Data;

/// <summary>
/// One SQL connection per scope. Right after opening, the data context is written to SESSION_CONTEXT with @read_only = 1, so no code
/// running later on the same session (including injected SQL) can change the tenant / legal entities seen by row-level security.
/// Pooled connections are reset by sp_reset_connection, which clears SESSION_CONTEXT (verified by integration test T-RLS-05).
/// SQL Server 2014 (ADR-106): the same keys go to sec.usp_set_data_context (see <see cref="SessionContextWriter"/>).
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
                _connection = SessionContextWriter.Open(options.ConnectionString, contextAccessor.Current);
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

    /// <summary>
    /// SQL Server 2014 (ADR-106): the same five read-only keys in one call. The context of a connection can be started once per reset of the
    /// pooled connection; error 50665 means the previous user of this server session started its context in the same 3 ms tick of
    /// sys.dm_exec_sessions.login_time – the connection is opened again (a new reset gives a new login time).
    /// </summary>
    private const string LegacySql = "EXEC sec.usp_set_data_context @TenantId, @LegalEntityIds, @UserId, @IsSystem, @CorrelationId;";

    /// <summary>sec.usp_set_session_context: the context of this connection was already started (read-only).</summary>
    public const int LegacyContextAlreadySet = 50665;

    /// <summary>Opens a connection and writes <paramref name="ctx"/> to its session context (the connection is disposed on failure).</summary>
    public static SqlConnection Open(string connectionString, DataContext ctx)
    {
        for (var attempt = 1; ; attempt++)
        {
            var conn = new SqlConnection(connectionString);
            try
            {
                conn.Open();
                Apply(conn, ctx);
                return conn;
            }
            catch (SqlException ex) when (SqlCompat.Legacy && ex.Number == LegacyContextAlreadySet && attempt < 5)
            {
                conn.Dispose();
                Thread.Sleep(5 * attempt);
            }
            catch
            {
                conn.Dispose();
                throw;
            }
        }
    }

    public static void Apply(SqlConnection connection, DataContext ctx)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = SqlCompat.Legacy ? LegacySql : Sql;
        cmd.Parameters.Add(new SqlParameter("@TenantId", SqlDbType.BigInt) { Value = (object?)ctx.TenantId ?? DBNull.Value });
        cmd.Parameters.Add(new SqlParameter("@LegalEntityIds", SqlDbType.NVarChar, 4000)
            { Value = ctx.LegalEntityIds.Count == 0 ? DBNull.Value : ctx.LegalEntityIdsCsv });
        cmd.Parameters.Add(new SqlParameter("@UserId", SqlDbType.BigInt) { Value = (object?)ctx.UserId ?? DBNull.Value });
        cmd.Parameters.Add(new SqlParameter("@IsSystem", SqlDbType.Bit) { Value = ctx.IsSystem });
        cmd.Parameters.Add(new SqlParameter("@CorrelationId", SqlDbType.NVarChar, 64) { Value = (object?)ctx.CorrelationId ?? DBNull.Value });
        cmd.ExecuteNonQuery();
    }
}
