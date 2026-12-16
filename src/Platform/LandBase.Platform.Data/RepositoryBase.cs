using Dapper;
using LandBase.Platform.Abstractions;

namespace LandBase.Platform.Data;

/// <summary>Thin helpers so repositories always pass the ambient transaction.</summary>
public abstract class RepositoryBase(IDbSession db)
{
    protected IDbSession Db { get; } = db;

    protected Task<IEnumerable<T>> QueryAsync<T>(string sql, object? p = null) => Db.Connection.QueryAsync<T>(sql, p, Db.Transaction);
    protected Task<T?> FirstAsync<T>(string sql, object? p = null) => Db.Connection.QueryFirstOrDefaultAsync<T>(sql, p, Db.Transaction);
    protected Task<T> ScalarAsync<T>(string sql, object? p = null) => Db.Connection.ExecuteScalarAsync<T>(sql, p, Db.Transaction)!;
    protected Task<int> ExecAsync(string sql, object? p = null) => Db.Connection.ExecuteAsync(sql, p, Db.Transaction);

    protected static string? Like(string? search) =>
        string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim().Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%";
}

public static class DapperSetup
{
    private static int _done;

    public static void Configure()
    {
        if (Interlocked.Exchange(ref _done, 1) == 1) return;
        SqlMapper.AddTypeHandler(new DateOnlyHandler());
        SqlMapper.AddTypeHandler(new NullableDateOnlyHandler());
    }

    private sealed class DateOnlyHandler : SqlMapper.TypeHandler<DateOnly>
    {
        public override void SetValue(System.Data.IDbDataParameter parameter, DateOnly value)
        {
            parameter.DbType = System.Data.DbType.Date;
            parameter.Value = value.ToDateTime(TimeOnly.MinValue);
        }

        public override DateOnly Parse(object value) => value switch
        {
            DateTime dt => DateOnly.FromDateTime(dt),
            DateOnly d => d,
            _ => DateOnly.Parse(value.ToString()!, System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    private sealed class NullableDateOnlyHandler : SqlMapper.TypeHandler<DateOnly?>
    {
        public override void SetValue(System.Data.IDbDataParameter parameter, DateOnly? value)
        {
            parameter.DbType = System.Data.DbType.Date;
            parameter.Value = value.HasValue ? value.Value.ToDateTime(TimeOnly.MinValue) : DBNull.Value;
        }

        public override DateOnly? Parse(object value) => value is null or DBNull ? null : value switch
        {
            DateTime dt => DateOnly.FromDateTime(dt),
            DateOnly d => d,
            _ => DateOnly.Parse(value.ToString()!, System.Globalization.CultureInfo.InvariantCulture),
        };
    }
}
