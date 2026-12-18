using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Dapper;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Reporting.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Reporting;

public sealed record StudioDatasetColumnDto(string Key, string Label, string Type, bool Dimension, IReadOnlyList<string> Aggregations,
    IReadOnlyList<string> FilterOps, IReadOnlyList<string>? Values);
public sealed record StudioDatasetDto(string Code, string Name, string Description, string Permission, IReadOnlyList<StudioDatasetColumnDto> Columns);
public sealed record StudioResultDto(string Dataset, IReadOnlyList<StudioResultColumnDto> Columns, IReadOnlyList<object?[]> Rows, int RowCount,
    bool Truncated, int Limit);

public sealed record SavedReportRequest(string? Name, string? Description, string? Visibility, StudioQueryRequest? Query, string? RowVersion = null);
public sealed record SavedReportDto(long Id, string Name, string? Description, string Dataset, string DatasetName, StudioDefinition Definition,
    string Visibility, long OwnerUserId, string? OwnerName, bool IsOwner, DateTime CreatedAt, DateTime? UpdatedAt, string RowVersion);
public sealed record CsvFile(string FileName, byte[] Content);

/// <summary>
/// M19 Report Studio slice 1 (ADR-073): ad-hoc queries over the code-defined datasets and saved report definitions. A query needs
/// rpt.report.view and the dataset's source permission, and sees only the projects of that permission's scope (the dashboard rule) within the
/// legal entities of the working context (RLS). Saved reports belong to the tenant: the owner alone edits or deletes (soft) them; SHARED ones
/// are visible to everyone holding the dataset permission, and always run with the viewer's own scope. Read-only on business data.
/// </summary>
public sealed class StudioService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IUserDirectory users,
    IAuditLog audit) : RepositoryBase(db)
{
    public const string Entity = "rpt.SavedReport";
    private static readonly string[] Visibilities = ["PRIVATE", "SHARED"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public IReadOnlyList<StudioDatasetDto> Datasets()
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        return StudioCatalogue.Datasets.Where(d => permissions.Has(d.Permission))
            .Select(d => new StudioDatasetDto(d.Code, d.Name, d.Description, d.Permission, d.Columns
                .Select(c => new StudioDatasetColumnDto(c.Key, c.Label, c.Type, c.Dimension, c.Aggregations, StudioType.FilterOps(c.Type), c.Values))
                .ToList()))
            .ToList();
    }

    public async Task<StudioResultDto> QueryAsync(StudioQueryRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        var ds = StudioCompiler.Dataset(r.Dataset);
        permissions.Ensure(ds.Permission);
        return await RunAsync(StudioCompiler.Compile(ds, r), ct);
    }

    private async Task<StudioResultDto> RunAsync(StudioCompiler.Plan plan, CancellationToken ct)
    {
        var scope = await access.ForPermissionAsync(plan.Dataset.Permission, ct);
        var p = new DynamicParameters();
        foreach (var (k, v) in plan.Parameters) p.Add(k, v);
        p.Add("top", plan.Definition.Limit + 1);
        p.Add("scopeAll", scope.All);
        p.Add("scopeIds", scope.ProjectIds.DefaultIfEmpty(-1).ToArray());
        var rows = new List<object?[]>();
        using (var reader = await Db.Connection.ExecuteReaderAsync(new CommandDefinition(StudioCompiler.Sql(plan), p, Db.Transaction,
                   commandTimeout: 60, cancellationToken: ct)))
        {
            while (reader.Read())
            {
                var row = new object?[reader.FieldCount];
                for (var i = 0; i < row.Length; i++)
                    row[i] = reader.IsDBNull(i) ? null : reader.GetValue(i) switch
                    {
                        DateTime d when plan.Columns[i].Type == StudioType.Date => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        string s => s.TrimEnd(),
                        var o => o,
                    };
                rows.Add(row);
            }
        }
        var truncated = rows.Count > plan.Definition.Limit;
        if (truncated) rows.RemoveAt(rows.Count - 1);
        return new StudioResultDto(plan.Dataset.Code, plan.Columns, rows, rows.Count, truncated, plan.Definition.Limit);
    }

    // ------------------------------------------------------------------------------------------------------------------ saved reports

    public async Task<IReadOnlyList<SavedReportDto>> ListAsync(CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        var rows = (await QueryAsync<Row>("""
            SELECT Id, ReportName, Description, DatasetCode, DefinitionJson, Visibility, OwnerUserId, CreatedAt, UpdatedAt, RowVersion
            FROM rpt.SavedReport
            WHERE IsDeleted = 0 AND (OwnerUserId = @UserId OR Visibility = 'SHARED')
            ORDER BY ReportName;
            """, new { me.UserId })).Where(Visible).ToList();
        return await ToDtosAsync(rows, ct);
    }

    public async Task<SavedReportDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        return (await ToDtosAsync([await LoadAsync(id)], ct))[0];
    }

    public async Task<SavedReportDto> CreateAsync(SavedReportRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportManage);
        var v = Validate(r);
        var id = await Db.InTransactionAsync(async () =>
        {
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO rpt.SavedReport (TenantId, ReportName, Description, DatasetCode, DefinitionJson, OwnerUserId, Visibility, CreatedBy)
                    OUTPUT INSERTED.Id
                    VALUES (@TenantId, @Name, @Description, @Dataset, @Json, @UserId, @Visibility, @UserId);
                    """, new { me.TenantId, v.Name, v.Description, v.Dataset, v.Json, me.UserId, v.Visibility });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException("Bạn đã có báo cáo cùng tên.", "RPT_REPORT_EXISTS");
            }
            await audit.WriteAsync("CREATE", Entity, newId, after: new { v.Name, v.Dataset, v.Visibility, definition = v.Json }, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<SavedReportDto> UpdateAsync(long id, SavedReportRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportManage);
        var rv = Input.RowVersion(r.RowVersion);
        var row = await LoadOwnAsync(id);
        var v = Validate(r);
        await Db.InTransactionAsync(async () =>
        {
            try
            {
                if (await ExecAsync("""
                        UPDATE rpt.SavedReport SET ReportName = @Name, Description = @Description, DatasetCode = @Dataset, DefinitionJson = @Json,
                            Visibility = @Visibility, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND OwnerUserId = @UserId AND IsDeleted = 0 AND RowVersion = @rv;
                        """, new { v.Name, v.Description, v.Dataset, v.Json, v.Visibility, me.UserId, id, rv }) == 0)
                    throw new ConcurrencyConflictException();
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException("Bạn đã có báo cáo cùng tên.", "RPT_REPORT_EXISTS");
            }
            await audit.WriteAsync("UPDATE", Entity, id, before: new { row.ReportName, Dataset = row.DatasetCode, row.Visibility, definition = row.DefinitionJson },
                after: new { v.Name, v.Dataset, v.Visibility, definition = v.Json }, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Soft delete by the owner (the definition stays for the audit trail).</summary>
    public async Task DeleteAsync(long id, string? rowVersion, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportManage);
        var rv = Input.RowVersion(rowVersion);
        var row = await LoadOwnAsync(id);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE rpt.SavedReport SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND OwnerUserId = @UserId AND IsDeleted = 0 AND RowVersion = @rv;
                    """, new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("DELETE", Entity, id, before: new { row.ReportName, Dataset = row.DatasetCode, row.Visibility }, ct: ct);
        }, ct: ct);
    }

    /// <summary>Runs the saved definition with the caller's own scope and returns it as CSV (UTF-8 with BOM, CRLF). Audited.</summary>
    public async Task<CsvFile> ExportCsvAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        permissions.Ensure(ReportingPermissions.ReportExport);
        var row = await LoadAsync(id);
        var ds = StudioCompiler.Dataset(row.DatasetCode);
        var def = Definition(row);
        var result = await RunAsync(StudioCompiler.Compile(ds, ToRequest(ds.Code, def)), ct);
        var csv = Csv(result);
        await Db.InTransactionAsync(() => audit.WriteAsync("EXPORT", Entity, id,
            after: new { format = "CSV", row.ReportName, Dataset = ds.Code, rows = result.RowCount, result.Truncated }, ct: ct), ct: ct);
        return new CsvFile($"{FileSafe(row.ReportName)}.csv", csv);
    }

    internal static byte[] Csv(StudioResultDto result)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(",", result.Columns.Select(c => Cell(c.Label)))).Append("\r\n");
        foreach (var r in result.Rows)
            sb.Append(string.Join(",", r.Select(v => v switch
            {
                null => "",
                string s => Cell(s),
                bool b => b ? "1" : "0",
                IFormattable f => Cell(f.ToString(null, CultureInfo.InvariantCulture)),
                var o => Cell(o.ToString() ?? ""),
            }))).Append("\r\n");
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    /// <summary>RFC 4180 quoting; text starting with a formula character is prefixed with an apostrophe (CSV injection).</summary>
    private static string Cell(string s)
    {
        if (s.Length > 0 && "=+-@\t\r".Contains(s[0]) && !decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out _)) s = "'" + s;
        return s.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    private static string FileSafe(string name)
    {
        var safe = new string(name.Select(ch => char.IsLetterOrDigit(ch) || ch is ' ' or '-' or '_' ? ch : '_').ToArray()).Trim();
        return safe.Length == 0 ? "bao-cao" : safe.Length > 100 ? safe[..100] : safe;
    }

    // ------------------------------------------------------------------------------------------------------------------ helpers

    internal sealed record Row(long Id, string ReportName, string? Description, string DatasetCode, string DefinitionJson, string Visibility,
        long OwnerUserId, DateTime CreatedAt, DateTime? UpdatedAt, byte[] RowVersion);

    private sealed record Valid(string Name, string? Description, string Dataset, string Json, string Visibility);

    private Valid Validate(SavedReportRequest r)
    {
        var name = Input.Text(r.Name, "name", 200);
        var description = Input.Optional(r.Description, "description", 1000);
        var visibility = Input.OneOf(r.Visibility ?? "PRIVATE", "visibility", Visibilities);
        if (r.Query is null) throw ValidationException.For("query", "Thiếu định nghĩa báo cáo.");
        var ds = StudioCompiler.Dataset(r.Query.Dataset);
        permissions.Ensure(ds.Permission);
        var plan = StudioCompiler.Compile(ds, r.Query);
        return new Valid(name, description, ds.Code, JsonSerializer.Serialize(plan.Definition, Json), visibility);
    }

    /// <summary>Own reports and shared ones, only for a dataset whose permission the caller holds; anything else reads as not found.</summary>
    private bool Visible(Row r) =>
        (r.OwnerUserId == me.UserId || r.Visibility == "SHARED") && StudioCatalogue.Find(r.DatasetCode) is { } ds && permissions.Has(ds.Permission);

    private async Task<Row> LoadAsync(long id)
    {
        var row = await FirstAsync<Row>("""
            SELECT Id, ReportName, Description, DatasetCode, DefinitionJson, Visibility, OwnerUserId, CreatedAt, UpdatedAt, RowVersion
            FROM rpt.SavedReport WHERE Id = @id AND IsDeleted = 0;
            """, new { id });
        return row is not null && Visible(row) ? row : throw new NotFoundException("Báo cáo", id);
    }

    private async Task<Row> LoadOwnAsync(long id)
    {
        var row = await LoadAsync(id);
        return row.OwnerUserId == me.UserId ? row
            : throw new AccessDeniedException("RPT_REPORT_NOT_OWNER", "Chỉ người tạo báo cáo được sửa hoặc xóa báo cáo.");
    }

    private static StudioDefinition Definition(Row r) =>
        JsonSerializer.Deserialize<StudioDefinition>(r.DefinitionJson, Json) ?? throw new InvalidOperationException($"Saved report {r.Id} has no definition.");

    private static StudioQueryRequest ToRequest(string dataset, StudioDefinition d) => new(dataset, d.Dimensions, d.Measures, d.Filters, d.Sort, d.Limit);

    private async Task<IReadOnlyList<SavedReportDto>> ToDtosAsync(IReadOnlyList<Row> rows, CancellationToken ct)
    {
        var owners = rows.Count == 0 ? [] : (await users.GetUsersAsync(rows.Select(r => r.OwnerUserId).Distinct().ToList(), ct)).ToDictionary(u => u.Id, u => u.FullName);
        return rows.Select(r => new SavedReportDto(r.Id, r.ReportName, r.Description, r.DatasetCode, StudioCatalogue.Find(r.DatasetCode)?.Name ?? r.DatasetCode,
            Definition(r), r.Visibility, r.OwnerUserId, owners.GetValueOrDefault(r.OwnerUserId), r.OwnerUserId == me.UserId, r.CreatedAt, r.UpdatedAt,
            Convert.ToBase64String(r.RowVersion))).ToList();
    }
}
