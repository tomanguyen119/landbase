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
    IReadOnlyList<string> FilterOps, IReadOnlyList<string>? Values, string? Catalogue = null, string? CustomEntity = null,
    IReadOnlyDictionary<string, string>? ValueLabels = null, bool UserRef = false);
public sealed record StudioDatasetDto(string Code, string Name, string Description, string Permission, IReadOnlyList<StudioDatasetColumnDto> Columns,
    string? DefaultDateColumn = null);
/// <summary>Receivable aging thresholds of the tenant (ADR-096): bucket codes derived from them; IsDefault = never set by the tenant.</summary>
public sealed record AgingSettingDto(IReadOnlyList<int> Thresholds, IReadOnlyList<string> Buckets, bool IsDefault);
public sealed record AgingSettingRequest(IReadOnlyList<int>? Thresholds);
/// <param name="Labels">Per dimension key: display labels of the codes / ids in the result (tenant catalogue labels, SELECT option labels, user
/// names – ADR-084). Rows keep the codes, so filters and drill-downs still use them.</param>
public sealed record StudioResultDto(string Dataset, IReadOnlyList<StudioResultColumnDto> Columns, IReadOnlyList<object?[]> Rows, int RowCount,
    bool Truncated, int Limit, StudioPivotDto? Pivot = null, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? Labels = null);

/// <summary>One row of a pivot (ADR-078): the row-dimension values, per column value the measures (in order), and the row total per measure.</summary>
public sealed record StudioPivotRowDto(IReadOnlyList<object?> Keys, IReadOnlyList<IReadOnlyList<object?>> Cells, IReadOnlyList<object?> Total);
/// <summary>
/// Pivot output (ADR-078): rows = the other dimensions, columns = the values of the pivot dimension × the measures. Totals are computed by the
/// database (GROUPING SETS), so they are right for every aggregation (an average of a total is the average of its rows, not a sum of averages).
/// </summary>
public sealed record StudioPivotDto(IReadOnlyList<StudioResultColumnDto> RowDimensions, StudioResultColumnDto ColumnDimension,
    IReadOnlyList<object?> ColumnValues, IReadOnlyList<StudioResultColumnDto> Measures, IReadOnlyList<StudioPivotRowDto> Rows,
    IReadOnlyList<IReadOnlyList<object?>> ColumnTotals, IReadOnlyList<object?> GrandTotal);

public sealed record SavedReportRequest(string? Name, string? Description, string? Visibility, StudioQueryRequest? Query, string? RowVersion = null);
public sealed record SavedReportDto(long Id, string Name, string? Description, string Dataset, string DatasetName, StudioDefinition Definition,
    string Visibility, long OwnerUserId, string? OwnerName, bool IsOwner, DateTime CreatedAt, DateTime? UpdatedAt, string RowVersion);
public sealed record CsvFile(string FileName, byte[] Content);
public sealed record ExportFile(string FileName, string ContentType, byte[] Content, int RowCount, bool Truncated);

/// <summary>
/// M19 Report Studio slice 1 (ADR-073): ad-hoc queries over the code-defined datasets and saved report definitions. A query needs
/// rpt.report.view and the dataset's source permission, and sees only the projects of that permission's scope (the dashboard rule) within the
/// legal entities of the working context (RLS). Saved reports belong to the tenant: the owner alone edits or deletes (soft) them; SHARED ones
/// are visible to everyone holding the dataset permission, and always run with the viewer's own scope. Read-only on business data.
/// </summary>
public sealed class StudioService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IUserDirectory users,
    IAuditLog audit, ICatalogue catalogue, IProjectDirectory projects, ITenantSettings settings) : RepositoryBase(db)
{
    public const string Entity = "rpt.SavedReport";
    private static readonly string[] Visibilities = ["PRIVATE", "SHARED"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<StudioDatasetDto>> DatasetsAsync(CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        var list = new List<StudioDatasetDto>();
        foreach (var d in StudioCatalogue.Datasets.Where(d => permissions.Has(d.Permission)))
        {
            var ds = await WithCustomFieldsAsync(d, ct);
            list.Add(new StudioDatasetDto(ds.Code, ds.Name, ds.Description, ds.Permission, ds.Columns
                .Select(c => new StudioDatasetColumnDto(c.Key, c.Label, c.Type, c.Dimension, c.Aggregations, StudioType.FilterOps(c.Type), c.Values,
                    c.Catalogue, c.CustomEntity, c.ValueLabels, c.UserRef))
                .ToList(), ds.DefaultDateColumn));
        }
        return list;
    }

    public async Task<StudioResultDto> QueryAsync(StudioQueryRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        var ds = await ResolveDatasetAsync(r.Dataset, ct);
        permissions.Ensure(ds.Permission);
        return await RunAsync(StudioCompiler.Compile(ds, r), ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ aging setting (ADR-096)

    public async Task<AgingSettingDto> AgingSettingAsync(CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        var json = await settings.GetAsync(TenantSettingKeys.AgingBuckets, ct);
        var t = StudioAging.Read(json);
        return new AgingSettingDto(t, StudioAging.Codes(t), json is null);
    }

    /// <summary>Tenant-wide aging thresholds (core.rule.manage: a tenant business setting; chief accountant to confirm – BQ-171). Audited.</summary>
    public async Task<AgingSettingDto> SaveAgingSettingAsync(AgingSettingRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.RuleManage);
        var t = StudioAging.Validate(r.Thresholds);
        await settings.SetAsync(TenantSettingKeys.AgingBuckets, JsonSerializer.Serialize(new StudioAging.Setting(t), Json), ct);
        return new AgingSettingDto(t, StudioAging.Codes(t), false);
    }

    // ------------------------------------------------------------------------------------------------------------------ custom fields (ADR-084)

    private IReadOnlyList<StudioCustomFields.Field>? _fields;

    /// <summary>
    /// The catalogue dataset plus the tenant's reportable custom fields as columns. Unknown dataset ⇒ 400. Row-entity fields need nothing more
    /// than the dataset permission (it is the entity's view permission); project fields need prj.project.view and are limited to its scope.
    /// </summary>
    internal async Task<StudioDataset> ResolveDatasetAsync(string? code, CancellationToken ct = default) =>
        await WithCustomFieldsAsync(StudioCompiler.Dataset(code), ct);

    private async Task<StudioDataset> WithCustomFieldsAsync(StudioDataset ds, CancellationToken ct)
    {
        if (ds.Code == "RECEIVABLE_AGING")
        {
            // The tenant's aging thresholds (ADR-096) replace the default bucket column.
            var column = StudioAging.Column(StudioAging.Read(await settings.GetAsync(TenantSettingKeys.AgingBuckets, ct)));
            ds = ds with { Columns = ds.Columns.Select(c => c.Key == column.Key ? column : c).ToArray() };
        }
        _fields ??= await LoadFieldsAsync();
        var extra = StudioCustomFields.Columns(ds, _fields, permissions.Has(ProjectPermissions.View));
        return extra.Count == 0 ? ds : ds with { Columns = [.. ds.Columns, .. extra] };
    }

    private async Task<IReadOnlyList<StudioCustomFields.Field>> LoadFieldsAsync()
    {
        var defs = (await QueryAsync<(long Id, string EntityType, string FieldCode, string Label, string DataType)>("""
            SELECT Id, EntityType, FieldCode, Label, DataType FROM rpt.vw_CustomFieldDefinition
            ORDER BY EntityType, DisplayOrder, FieldCode;
            """)).ToList();
        if (defs.Count == 0) return [];
        var options = (await QueryAsync<(long FieldId, string OptionCode, string Label)>("""
            SELECT FieldId, OptionCode, Label FROM rpt.vw_CustomFieldOption ORDER BY FieldId, DisplayOrder, OptionCode;
            """)).GroupBy(o => o.FieldId).ToDictionary(g => g.Key, g => (IReadOnlyDictionary<string, string>)g.ToDictionary(o => o.OptionCode, o => o.Label));
        return defs.Select(d => new StudioCustomFields.Field(d.Id, d.EntityType, d.FieldCode, d.Label, d.DataType,
            options.GetValueOrDefault(d.Id) ?? new Dictionary<string, string>())).ToList();
    }

    /// <summary>Display labels of the codes / ids found in the result's dimensions (catalogue items, SELECT options, user names).</summary>
    private async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>?> LabelsAsync(StudioCompiler.Plan plan,
        IReadOnlyList<object?[]> rows, CancellationToken ct)
    {
        var labels = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        for (var i = 0; i < plan.DimensionColumns.Count; i++)
        {
            var col = plan.DimensionColumns[i];
            var key = plan.Columns[i].Key;
            if (key != col.Key) continue;   // bucketed date: no labels
            var present = rows.Select(r => r[i] is { } v ? Convert.ToString(v, CultureInfo.InvariantCulture) : null).OfType<string>().ToHashSet(StringComparer.Ordinal);
            if (present.Count == 0) continue;
            IReadOnlyDictionary<string, string>? source = null;
            if (col.Catalogue is { } type)
                source = (await catalogue.ItemsAsync(type, includeInactive: true, ct)).GroupBy(x => x.Code).ToDictionary(g => g.Key, g => g.First().Label);
            else if (col.ValueLabels is { } options) source = options;
            else if (col.UserRef)
            {
                var ids = present.Select(x => long.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0).Where(x => x > 0).ToList();
                source = (await users.GetUsersAsync(ids, ct)).ToDictionary(u => u.Id.ToString(CultureInfo.InvariantCulture), u => u.FullName);
            }
            else if (col.Key == "SubdivisionId")
            {
                // Block / tower names instead of bare ids (found in the browser: the studio showed "1", "2"); M04 directory, RLS applies.
                var map2 = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var x in present)
                    if (long.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && await projects.GetSubdivisionAsync(id, ct) is { } sd)
                        map2[x] = $"{sd.SubdivisionCode} – {sd.SubdivisionName}";
                source = map2;
            }
            if (source is null) continue;
            var map = present.Where(source.ContainsKey).ToDictionary(x => x, x => source[x], StringComparer.Ordinal);
            if (map.Count > 0) labels[key] = map;
        }
        return labels.Count == 0 ? null : labels;
    }

    private async Task<StudioResultDto> RunAsync(StudioCompiler.Plan plan, CancellationToken ct)
    {
        var scope = await access.ForPermissionAsync(plan.Dataset.Permission, ct);
        var p = new DynamicParameters();
        foreach (var (k, v) in plan.Parameters) p.Add(k, v);
        p.Add("top", StudioCompiler.RowsToRead(plan));
        p.Add("scopeAll", scope.All);
        p.Add("scopeIds", scope.ProjectIds.DefaultIfEmpty(-1).ToArray());
        if (plan.UsesProjectFields)
        {
            var projectScope = await access.ForPermissionAsync(ProjectPermissions.View, ct);
            p.Add("cfpAll", projectScope.All);
            p.Add("cfpIds", projectScope.ProjectIds.DefaultIfEmpty(-1).ToArray());
        }
        var rows = new List<object?[]>();
        var width = plan.Columns.Count;
        var flags = new List<(int Gr, int Gc)>();
        try
        {
            using var reader = await Db.Connection.ExecuteReaderAsync(new CommandDefinition(StudioCompiler.Sql(plan), p, Db.Transaction,
                commandTimeout: 60, cancellationToken: ct));
            while (reader.Read())
            {
                var row = new object?[width];
                for (var i = 0; i < width; i++)
                    row[i] = reader.IsDBNull(i) ? null : reader.GetValue(i) switch
                    {
                        DateTime d when plan.Columns[i].Type == StudioType.Date => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        string s => s.TrimEnd(),
                        var o => o,
                    };
                rows.Add(row);
                if (plan.Pivot is not null) flags.Add((Convert.ToInt32(reader.GetValue(width)), Convert.ToInt32(reader.GetValue(width + 1))));
            }
        }
        catch (SqlException e) when (e.Number is 8115 or 8134)
        {
            throw new BusinessRuleException("RPT_CALC_OVERFLOW", "Chỉ số tính toán vượt quá giới hạn số học – kiểm tra lại biểu thức.");
        }
        var truncated = !plan.IsTopN && rows.Count > plan.Definition.Limit;
        if (truncated) { rows.RemoveAt(rows.Count - 1); if (flags.Count > 0) flags.RemoveAt(flags.Count - 1); }
        var labels = await LabelsAsync(plan, rows, ct);
        if (plan.Pivot is null) return new StudioResultDto(plan.Dataset.Code, plan.Columns, rows, rows.Count, truncated, plan.Definition.Limit, Labels: labels);
        var (pivot, cells) = BuildPivot(plan, rows, flags);
        return new StudioResultDto(plan.Dataset.Code, plan.Columns, cells, cells.Count, truncated, plan.Definition.Limit, pivot, labels);
    }

    /// <summary>Arranges the GROUPING SETS rows: cells (row × column), row totals, column totals and the grand total.</summary>
    internal static (StudioPivotDto Pivot, List<object?[]> Cells) BuildPivot(StudioCompiler.Plan plan, IReadOnlyList<object?[]> rows,
        IReadOnlyList<(int Gr, int Gc)> flags)
    {
        var dims = plan.DimensionCount;
        var col = plan.Pivot!.ColumnIndex;
        var rowIdx = Enumerable.Range(0, dims).Where(i => i != col).ToList();
        var measures = plan.Columns.Skip(dims).ToList();
        object?[] Measures(object?[] r) => r.Skip(dims).ToArray();
        static string KeyOf(IEnumerable<object?> values) => string.Join("\u001f", values.Select(v => v is null ? "\u0000" : Convert.ToString(v, CultureInfo.InvariantCulture)));
        var hasRows = rowIdx.Count > 0;

        var columnValues = new List<object?>();
        var columnTotals = new List<IReadOnlyList<object?>>();
        object?[] grand = new object?[measures.Count];
        var rowOrder = new List<(string Key, object?[] Keys)>();
        var rowTotals = new Dictionary<string, object?[]>();
        var cellMap = new Dictionary<(string Row, string Col), object?[]>();
        var cells = new List<object?[]>();
        for (var i = 0; i < rows.Count; i++)
        {
            var (gr, gc) = flags[i];
            var r = rows[i];
            var rowKeys = rowIdx.Select(x => r[x]).ToArray();
            var rk = KeyOf(rowKeys);
            var ck = KeyOf([r[col]]);
            if (gc == 1 && (gr == 1 || !hasRows)) grand = Measures(r);
            else if (gc == 1) { rowTotals[rk] = Measures(r); rowOrder.Add((rk, rowKeys)); }
            else if (gr == 1 && hasRows) { columnValues.Add(r[col]); columnTotals.Add(Measures(r)); }
            else
            {
                cells.Add(r);
                cellMap[(rk, ck)] = Measures(r);
                if (!hasRows) { columnValues.Add(r[col]); columnTotals.Add(Measures(r)); }
            }
        }
        if (columnValues.Count > StudioCompiler.MaxPivotColumns)
            throw ValidationException.For("pivot.column", $"Cột xoay có quá nhiều giá trị (tối đa {StudioCompiler.MaxPivotColumns}) – thêm điều kiện lọc hoặc chọn chiều khác.");
        if (!hasRows) rowOrder.Add((KeyOf([]), []));
        var empty = new object?[measures.Count];
        var pivotRows = rowOrder.Select(ro => new StudioPivotRowDto(ro.Keys,
            columnValues.Select(cv => (IReadOnlyList<object?>)(cellMap.GetValueOrDefault((ro.Key, KeyOf([cv]))) ?? empty)).ToList(),
            hasRows ? rowTotals.GetValueOrDefault(ro.Key) ?? empty : grand)).ToList();
        var pivot = new StudioPivotDto(rowIdx.Select(i => plan.Columns[i]).ToList(), plan.Columns[col], columnValues, measures, pivotRows, columnTotals, grand);
        return (pivot, cells);
    }

    /// <summary>
    /// The table an export writes (CSV and XLSX share it): the result as returned, or for a pivot the crossed layout with a total column per
    /// measure and a final "Tổng cộng" row.
    /// </summary>
    /// <param name="withCodes">"Xuất kèm mã" (ADR-096, BQ-178): every labelled column (catalogue codes, SELECT options, user ids) becomes two
    /// columns – "… (mã)" with the stable code, then the label – so a file re-imported elsewhere (accounting, HROnline) keys on codes, not on labels
    /// a tenant may rename. Default: labels only, for human readers.</param>
    internal static (IReadOnlyList<StudioResultColumnDto> Headers, IReadOnlyList<object?[]> Rows) Tabulate(StudioResultDto result, bool withCodes = false)
    {
        if (withCodes && result.Labels is { Count: > 0 } labelMaps)
        {
            var (h, rs) = Tabulate(result with { Labels = null });   // the codes, crossed for a pivot
            var (_, labelled) = Tabulate(result);                       // the same layout with labels
            var doubled = h.Select((c, i) => labelMaps.ContainsKey(c.Key) && c.Kind == "DIMENSION" ? i : -1).Where(i => i >= 0).ToHashSet();
            if (doubled.Count > 0)
            {
                var headers2 = new List<StudioResultColumnDto>();
                for (var i = 0; i < h.Count; i++)
                {
                    if (doubled.Contains(i)) headers2.Add(h[i] with { Key = h[i].Key + "#code", Label = h[i].Label + " (mã)", Type = StudioType.Text });
                    headers2.Add(h[i]);
                }
                var rows2 = rs.Select((r, ri) =>
                {
                    var outRow = new List<object?>();
                    for (var i = 0; i < r.Length; i++)
                    {
                        if (doubled.Contains(i)) outRow.Add(r[i]);
                        outRow.Add(labelled[ri][i]);
                    }
                    return outRow.ToArray();
                }).ToList();
                return (headers2, rows2);
            }
        }
        // Codes become the tenant's labels in files (ADR-084); the code stays when no label is known.
        object? L(string key, object? v) =>
            v is not null && result.Labels?.GetValueOrDefault(key) is { } map && map.TryGetValue(Convert.ToString(v, CultureInfo.InvariantCulture)!, out var label)
                ? label : v;
        if (result.Pivot is not { } pv)
            return (result.Columns, result.Labels is null ? result.Rows
                : result.Rows.Select(r => r.Select((v, i) => i < result.Columns.Count ? L(result.Columns[i].Key, v) : v).ToArray()).ToList());
        var headers = new List<StudioResultColumnDto>();
        var rowDims = pv.RowDimensions.Count > 0 ? pv.RowDimensions : [new StudioResultColumnDto("_", "", StudioType.Text, "DIMENSION")];
        headers.AddRange(rowDims);
        string Text(object? v) => L(pv.ColumnDimension.Key, v) is not { } x ? "(trống)" : Convert.ToString(x, CultureInfo.InvariantCulture) ?? "";
        foreach (var cv in pv.ColumnValues)
            foreach (var m in pv.Measures)
                headers.Add(m with { Key = $"{pv.ColumnDimension.Key}={Text(cv)}|{m.Key}", Label = pv.Measures.Count == 1 ? Text(cv) : $"{Text(cv)} – {m.Label}" });
        foreach (var m in pv.Measures)
            headers.Add(m with { Key = $"total|{m.Key}", Label = pv.Measures.Count == 1 ? "Tổng" : $"Tổng – {m.Label}" });
        var rows = new List<object?[]>();
        foreach (var r in pv.Rows)
            rows.Add([.. pv.RowDimensions.Count > 0 ? r.Keys.Select((k, i) => L(pv.RowDimensions[i].Key, k)) : ["Tất cả"], .. r.Cells.SelectMany(c => c), .. r.Total]);
        if (pv.RowDimensions.Count > 0)
            rows.Add([.. Enumerable.Range(0, rowDims.Count).Select(i => i == 0 ? (object?)"Tổng cộng" : null), .. pv.ColumnTotals.SelectMany(c => c), .. pv.GrandTotal]);
        return (headers, rows);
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
        var v = await ValidateAsync(r, ct);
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
        var v = await ValidateAsync(r, ct);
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
    public async Task<CsvFile> ExportCsvAsync(long id, CancellationToken ct = default, bool withCodes = false)
    {
        var f = await ExportAsync(id, "CSV", ct, withCodes);
        return new CsvFile(f.FileName, f.Content);
    }

    /// <summary>
    /// Runs the saved definition with the caller's own scope and returns it as CSV or XLSX (ADR-073, ADR-078). Needs rpt.report.view,
    /// rpt.report.export and the dataset permission; audited (EXPORT, format, rows, truncated).
    /// </summary>
    public async Task<ExportFile> ExportAsync(long id, string format, CancellationToken ct = default, bool withCodes = false)
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        permissions.Ensure(ReportingPermissions.ReportExport);
        var row = await LoadAsync(id);
        var file = await RenderAsync(row, format, ct, withCodes);
        await Db.InTransactionAsync(() => audit.WriteAsync("EXPORT", Entity, id,
            after: new { format, row.ReportName, Dataset = row.DatasetCode, rows = file.RowCount, file.Truncated, withCodes }, ct: ct), ct: ct);
        return file;
    }

    /// <summary>The saved report as a file for the current user (no audit, no permission check – the callers do both).</summary>
    internal async Task<ExportFile> RenderAsync(Row row, string format, CancellationToken ct, bool withCodes = false)
    {
        var ds = await ResolveDatasetAsync(row.DatasetCode, ct);
        var result = await RunAsync(StudioCompiler.Compile(ds, ToRequest(ds.Code, Definition(row))), ct);
        return format == "XLSX"
            ? new ExportFile($"{FileSafe(row.ReportName)}.xlsx", StudioXlsx.ContentType, StudioXlsx.Write(row.ReportName, result, withCodes), result.RowCount, result.Truncated)
            : new ExportFile($"{FileSafe(row.ReportName)}.csv", "text/csv; charset=utf-8", Csv(result, withCodes), result.RowCount, result.Truncated);
    }

    internal static byte[] Csv(StudioResultDto result, bool withCodes = false)
    {
        var (headers, rows) = Tabulate(result, withCodes);
        var sb = new StringBuilder();
        sb.Append(string.Join(",", headers.Select(c => Cell(c.Label)))).Append("\r\n");
        foreach (var r in rows)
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

    internal static string FileSafe(string name)
    {
        var safe = new string(name.Select(ch => char.IsLetterOrDigit(ch) || ch is ' ' or '-' or '_' ? ch : '_').ToArray()).Trim();
        return safe.Length == 0 ? "bao-cao" : safe.Length > 100 ? safe[..100] : safe;
    }

    // ------------------------------------------------------------------------------------------------------------------ helpers

    internal sealed record Row(long Id, string ReportName, string? Description, string DatasetCode, string DefinitionJson, string Visibility,
        long OwnerUserId, DateTime CreatedAt, DateTime? UpdatedAt, byte[] RowVersion);

    private sealed record Valid(string Name, string? Description, string Dataset, string Json, string Visibility);

    private async Task<Valid> ValidateAsync(SavedReportRequest r, CancellationToken ct)
    {
        var name = Input.Text(r.Name, "name", 200);
        var description = Input.Optional(r.Description, "description", 1000);
        var visibility = Input.OneOf(r.Visibility ?? "PRIVATE", "visibility", Visibilities);
        if (r.Query is null) throw ValidationException.For("query", "Thiếu định nghĩa báo cáo.");
        var ds = await ResolveDatasetAsync(r.Query.Dataset, ct);
        permissions.Ensure(ds.Permission);
        var plan = StudioCompiler.Compile(ds, r.Query);
        return new Valid(name, description, ds.Code, JsonSerializer.Serialize(plan.Definition, Json), visibility);
    }

    /// <summary>Own reports and shared ones, only for a dataset whose permission the caller holds; anything else reads as not found.</summary>
    private bool Visible(Row r) =>
        (r.OwnerUserId == me.UserId || r.Visibility == "SHARED") && StudioCatalogue.Find(r.DatasetCode) is { } ds && permissions.Has(ds.Permission);

    internal async Task<Row> LoadAsync(long id)
    {
        var row = await FirstAsync<Row>("""
            SELECT Id, ReportName, Description, DatasetCode, DefinitionJson, Visibility, OwnerUserId, CreatedAt, UpdatedAt, RowVersion
            FROM rpt.SavedReport WHERE Id = @id AND IsDeleted = 0;
            """, new { id });
        return row is not null && Visible(row) ? row : throw new NotFoundException("Báo cáo", id);
    }

    internal async Task<Row> LoadOwnAsync(long id)
    {
        var row = await LoadAsync(id);
        return row.OwnerUserId == me.UserId ? row
            : throw new AccessDeniedException("RPT_REPORT_NOT_OWNER", "Chỉ người tạo báo cáo được sửa hoặc xóa báo cáo.");
    }

    internal static StudioDefinition Definition(Row r) =>
        JsonSerializer.Deserialize<StudioDefinition>(r.DefinitionJson, Json) ?? throw new InvalidOperationException($"Saved report {r.Id} has no definition.");

    private static StudioQueryRequest ToRequest(string dataset, StudioDefinition d) =>
        new(dataset, d.Dimensions, d.Measures, d.Filters, d.Sort, d.Limit, d.Calculated, d.Top, d.Pivot);

    private async Task<IReadOnlyList<SavedReportDto>> ToDtosAsync(IReadOnlyList<Row> rows, CancellationToken ct)
    {
        var owners = rows.Count == 0 ? [] : (await users.GetUsersAsync(rows.Select(r => r.OwnerUserId).Distinct().ToList(), ct)).ToDictionary(u => u.Id, u => u.FullName);
        return rows.Select(r => new SavedReportDto(r.Id, r.ReportName, r.Description, r.DatasetCode, StudioCatalogue.Find(r.DatasetCode)?.Name ?? r.DatasetCode,
            Definition(r), r.Visibility, r.OwnerUserId, owners.GetValueOrDefault(r.OwnerUserId), r.OwnerUserId == me.UserId, r.CreatedAt, r.UpdatedAt,
            Convert.ToBase64String(r.RowVersion))).ToList();
    }
}
