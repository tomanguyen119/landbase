using System.Globalization;
using System.Text.Json;
using LandBase.Modules.Reporting.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Reporting;

public sealed record DashboardWidgetRequest(string? Title, string? Type, long? SavedReportId, StudioQueryRequest? Query, JsonElement? Visual,
    int? X, int? Y, int? W, int? H);
public sealed record DashboardRequest(string? Name, string? Description, string? Visibility, IReadOnlyList<DashboardWidgetRequest>? Widgets,
    string? RowVersion = null, IReadOnlyList<DashboardShareDto>? Shares = null);
/// <summary>A person (USER), role (ROLE) or department (DEPARTMENT) a SHARED_TARGETED dashboard is shared with (ADR-096).</summary>
public sealed record DashboardShareDto(string? TargetType, long? TargetId, string? Name = null);
public sealed record DashboardShareTargetsDto(IReadOnlyList<AudienceOption> Roles, IReadOnlyList<AudienceOption> Departments);
public sealed record DashboardCopyRequest(string? TemplateCode, string? Name);
public sealed record DashboardFilter(DateOnly? From, DateOnly? To, long? ProjectId, long? LegalEntityId);
public sealed record DashboardPreviewRequest(DashboardWidgetRequest? Widget, DateOnly? From, DateOnly? To, long? ProjectId, long? LegalEntityId);
public sealed record DashboardHomeRequest(long? DashboardId);

public sealed record DashboardSummaryDto(long Id, string Name, string? Description, string Visibility, long OwnerUserId, string? OwnerName, bool IsOwner,
    bool IsHome, int WidgetCount, string? TemplateCode, DateTime CreatedAt, DateTime? UpdatedAt);
public sealed record DashboardWidgetDto(long Id, string Title, string Type, long? SavedReportId, string? SavedReportName, string? Dataset,
    string? DatasetName, StudioDefinition? Definition, DashboardVisual? Visual, int X, int Y, int W, int H, bool Accessible,
    IReadOnlyList<string> Filters);
public sealed record DynamicDashboardDto(long Id, string Name, string? Description, string Visibility, long OwnerUserId, string? OwnerName, bool IsOwner,
    bool IsHome, string? TemplateCode, long? SourceDashboardId, DateTime CreatedAt, DateTime? UpdatedAt, string RowVersion,
    IReadOnlyList<DashboardWidgetDto> Widgets, IReadOnlyList<DashboardShareDto>? Shares = null);
public sealed record DashboardWidgetDataDto(StudioResultDto Result, DashboardVisual Visual, IReadOnlyList<string> AppliedFilters,
    IReadOnlyList<string> IgnoredFilters, DashboardComparisonDto? Comparison = null, Targets.TargetComparisonDto? Target = null);
/// <summary>
/// KPI vs the previous period of the same length (ADR-084). Status: OK; NO_DATE_RANGE (the dashboard has no from AND to); NOT_APPLICABLE (the
/// widget's dataset has no date column for the range). ChangePercent is null when the previous value is 0 or missing.
/// </summary>
public sealed record DashboardComparisonDto(string Status, DateOnly? From = null, DateOnly? To = null, DateOnly? PreviousFrom = null,
    DateOnly? PreviousTo = null, decimal? Current = null, decimal? Previous = null, decimal? ChangePercent = null);
public sealed record DashboardTemplateDto(string Code, string Name, string Description, int WidgetCount, int AvailableWidgetCount,
    IReadOnlyList<string> Datasets);

/// <summary>
/// Dynamic dashboards (ADR-077): a grid of widgets over the Report Studio, each widget sourced from a saved report or an inline studio query and
/// validated exactly like the studio (whitelisted catalogue, StudioCompiler) plus a checked visual config. Widget data is ALWAYS computed through
/// <see cref="StudioService.QueryAsync"/> for the viewer – the viewer's rpt.report.view, dataset permission, project scope and legal entities (RLS) –
/// so a shared dashboard shares the layout, never the owner's data. The owner alone edits / deletes (soft); others with rpt.report.manage may duplicate.
/// Dashboard-level filters (date range, project, legal entity) are added as studio filters to widgets whose dataset has the matching column.
/// </summary>
public sealed class DynamicDashboardService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IUserDirectory users, IAuditLog audit,
    StudioService studio, IUserAudience audience, LandBase.Modules.Project.Contracts.IProjectAccess access, Targets.TargetComparer targets) : RepositoryBase(db)
{
    public const string Entity = "rpt.Dashboard";
    public const int MaxWidgets = 24;
    /// <summary>Studio filters a widget may carry itself: the studio limit minus the three dashboard-level filters.</summary>
    public const int MaxWidgetFilters = StudioCompiler.MaxFilters - 3;
    /// <summary>ADR-096 (BQ-170): PRIVATE; SHARED_TARGETED – chosen people / roles / departments (the default of "Share"); SHARED_ALL – everyone
    /// with rpt.report.view. "SHARED" (ADR-077) is read as SHARED_ALL. Data always follows the viewer's permissions.</summary>
    public const string Private = "PRIVATE", Targeted = "SHARED_TARGETED", All = "SHARED_ALL";
    private static readonly string[] Visibilities = [Private, Targeted, All];
    public const int MaxShares = 100;
    private static readonly string[] ShareTypes = ["USER", "ROLE", "DEPARTMENT"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ------------------------------------------------------------------------------------------------------------------ read

    public async Task<IReadOnlyList<DashboardSummaryDto>> ListAsync(CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        var rows = (await QueryAsync<SummaryRow>($"""
            SELECT d.Id, d.DashboardName, d.Description, d.Visibility, d.OwnerUserId, d.TemplateCode, d.CreatedAt, d.UpdatedAt,
                   (SELECT COUNT(*) FROM rpt.DashboardWidget w WHERE w.DashboardId = d.Id) AS WidgetCount,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM rpt.DashboardHome h WHERE h.DashboardId = d.Id AND h.UserId = @UserId) THEN 1 ELSE 0 END AS bit) AS IsHome
            FROM rpt.Dashboard d
            WHERE d.IsDeleted = 0 AND ({VisibleSql("d")})
            ORDER BY CASE WHEN d.OwnerUserId = @UserId THEN 0 ELSE 1 END, d.DashboardName;
            """, await VisibleArgsAsync(ct))).ToList();
        var owners = await OwnerNamesAsync(rows.Select(r => r.OwnerUserId), ct);
        return rows.Select(r => new DashboardSummaryDto(r.Id, r.DashboardName, r.Description, r.Visibility, r.OwnerUserId, owners.GetValueOrDefault(r.OwnerUserId),
            r.OwnerUserId == me.UserId, r.IsHome, r.WidgetCount, r.TemplateCode, r.CreatedAt, r.UpdatedAt)).ToList();
    }

    public async Task<DynamicDashboardDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        var d = await LoadAsync(id);
        var widgets = await WidgetsAsync(id);
        var home = await ScalarAsync<long?>("SELECT DashboardId FROM rpt.DashboardHome WHERE UserId = @UserId;", new { me.UserId });
        var owners = await OwnerNamesAsync([d.OwnerUserId], ct);
        var list = new List<DashboardWidgetDto>();
        foreach (var w in widgets) list.Add(await WidgetDtoAsync(w, ct));
        // The share list is the owner's business (who sees it); viewers do not get it.
        var shares = d.OwnerUserId == me.UserId ? await SharesAsync(id, ct) : null;
        return new DynamicDashboardDto(d.Id, d.DashboardName, d.Description, d.Visibility, d.OwnerUserId, owners.GetValueOrDefault(d.OwnerUserId),
            d.OwnerUserId == me.UserId, home == d.Id, d.TemplateCode, d.SourceDashboardId, d.CreatedAt, d.UpdatedAt, Convert.ToBase64String(d.RowVersion), list,
            shares);
    }

    public IReadOnlyList<DashboardTemplateDto> Templates()
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        return DashboardTemplates.List.Select(t => new DashboardTemplateDto(t.Code, t.Name, t.Description, t.Widgets.Length,
            t.Widgets.Count(w => CanUse(w.Query.Dataset)), t.Widgets.Select(w => w.Query.Dataset!).Distinct().ToList())).ToList();
    }

    // ------------------------------------------------------------------------------------------------------------------ write (owner)

    public async Task<DynamicDashboardDto> CreateAsync(DashboardRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportManage);
        var head = ReadHead(r);
        var shares = await ValidateSharesAsync(head.Visibility, r.Shares, ct);
        var widgets = await ValidateWidgetsAsync(r.Widgets, head.Visibility, ct);
        var id = await InsertAsync(head, widgets, null, null, new { }, ct, shares);
        return await GetAsync(id, ct);
    }

    public async Task<DynamicDashboardDto> UpdateAsync(long id, DashboardRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportManage);
        var rv = Input.RowVersion(r.RowVersion);
        var d = await LoadOwnAsync(id);
        var head = ReadHead(r);
        var shares = await ValidateSharesAsync(head.Visibility, r.Shares, ct);
        var widgets = await ValidateWidgetsAsync(r.Widgets, head.Visibility, ct);
        var before = await WidgetsAsync(id);
        var sharesBefore = await SharesAsync(id, ct);
        await Db.InTransactionAsync(async () =>
        {
            try
            {
                if (await ExecAsync("""
                        UPDATE rpt.Dashboard SET DashboardName = @Name, Description = @Description, Visibility = @Visibility,
                            UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND OwnerUserId = @UserId AND IsDeleted = 0 AND RowVersion = @rv;
                        """, new { head.Name, head.Description, head.Visibility, me.UserId, id, rv }) == 0)
                    throw new ConcurrencyConflictException();
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException("Bạn đã có dashboard cùng tên.", "RPT_DASHBOARD_EXISTS");
            }
            await ExecAsync("DELETE FROM rpt.DashboardWidget WHERE DashboardId = @id;", new { id });
            await InsertWidgetsAsync(id, widgets);
            await ReplaceSharesAsync(id, shares);
            await audit.WriteAsync("UPDATE", Entity, id,
                before: new { name = d.DashboardName, d.Visibility, shares = sharesBefore.Select(x => new { x.TargetType, x.TargetId }).ToList(),
                    widgets = before.Select(AuditWidget).ToList() },
                after: new { head.Name, head.Visibility, shares = shares.Select(x => new { x.TargetType, x.TargetId }).ToList(),
                    widgets = widgets.Select(AuditWidget).ToList() }, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Soft delete by the owner; home choices pointing at it are removed.</summary>
    public async Task DeleteAsync(long id, string? rowVersion, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportManage);
        var rv = Input.RowVersion(rowVersion);
        var d = await LoadOwnAsync(id);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE rpt.Dashboard SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND OwnerUserId = @UserId AND IsDeleted = 0 AND RowVersion = @rv;
                    """, new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await ExecAsync("DELETE FROM rpt.DashboardHome WHERE DashboardId = @id;", new { id });
            await audit.WriteAsync("DELETE", Entity, id, before: new { name = d.DashboardName, d.Visibility }, ct: ct);
        }, ct: ct);
    }

    /// <summary>A PRIVATE copy for the caller of a template: only the widgets whose dataset the caller may read.</summary>
    public async Task<DynamicDashboardDto> FromTemplateAsync(DashboardCopyRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportManage);
        var t = DashboardTemplates.Find(r.TemplateCode) ?? throw ValidationException.For("templateCode", "Mẫu dashboard không có trong danh mục.");
        var usable = t.Widgets.Where(w => CanUse(w.Query.Dataset)).ToList();
        if (usable.Count == 0)
            throw new BusinessRuleException("RPT_TEMPLATE_NO_DATASET", "Bạn chưa có quyền xem nguồn dữ liệu nào của mẫu này.");
        var requests = usable.Select(w => new DashboardWidgetRequest(w.Title, w.Type, null, w.Query, JsonDocument.Parse(w.Visual).RootElement,
            w.X, w.Y, w.W, w.H)).ToList();
        var widgets = await ValidateWidgetsAsync(requests, "PRIVATE", ct);
        var name = await FreeNameAsync(Input.Optional(r.Name, "name", 200) ?? t.Name);
        var id = await InsertAsync(new Head(name, t.Description, "PRIVATE"), widgets, t.Code, null,
            new { template = t.Code, skippedWidgets = t.Widgets.Length - usable.Count }, ct);
        return await GetAsync(id, ct);
    }

    /// <summary>A PRIVATE copy for the caller of a dashboard they can see; widgets whose source the caller cannot use are left out.</summary>
    public async Task<DynamicDashboardDto> DuplicateAsync(long id, DashboardCopyRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportManage);
        var d = await LoadAsync(id);
        var requests = new List<DashboardWidgetRequest>();
        foreach (var w in await WidgetsAsync(id))
        {
            var dto = await WidgetDtoAsync(w, ct);
            if (!dto.Accessible) continue;
            requests.Add(new DashboardWidgetRequest(w.Title, w.WidgetType, w.SavedReportId,
                w.DefinitionJson is null ? null : ToRequest(w.DatasetCode!, w.DefinitionJson), JsonDocument.Parse(w.VisualJson).RootElement,
                w.GridX, w.GridY, w.GridW, w.GridH));
        }
        var widgets = await ValidateWidgetsAsync(requests, "PRIVATE", ct);
        var name = await FreeNameAsync(Input.Optional(r.Name, "name", 200) ?? Trim200($"{d.DashboardName} (bản sao)"));
        var newId = await InsertAsync(new Head(name, d.Description, "PRIVATE"), widgets, d.TemplateCode, id, new { duplicatedFrom = id }, ct);
        return await GetAsync(newId, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ data (viewer)

    /// <summary>One widget's data, computed with the viewer's own permissions and scope, the dashboard filters applied where they fit.</summary>
    public async Task<DashboardWidgetDataDto> DataAsync(long id, long widgetId, DashboardFilter f, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        await LoadAsync(id);
        var w = await LoadWidgetAsync(id, widgetId);
        var (ds, request) = await SourceAsync(w.SavedReportId, w.DatasetCode, w.DefinitionJson, ct);
        return await RunAsync(ds, request, DashboardVisuals.Read(w.VisualJson), f, ct);
    }

    /// <summary>Live preview of a widget being edited (not stored): same validation as a save, same viewer-scoped run.</summary>
    public async Task<DashboardWidgetDataDto> PreviewAsync(DashboardPreviewRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        if (r.Widget is null) throw ValidationException.For("widget", "Thiếu widget.");
        var v = await ValidateWidgetAsync(r.Widget, "widget", null, ct);
        var (ds, request) = await SourceAsync(v.SavedReportId, v.DatasetCode, v.DefinitionJson, ct);
        return await RunAsync(ds, request, v.Visual, new DashboardFilter(r.From, r.To, r.ProjectId, r.LegalEntityId), ct);
    }

    /// <summary>CSV of one widget's data as the viewer sees it (rpt.report.export; audited on the dashboard).</summary>
    public async Task<CsvFile> ExportCsvAsync(long id, long widgetId, DashboardFilter f, CancellationToken ct = default, bool withCodes = false)
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        permissions.Ensure(ReportingPermissions.ReportExport);
        var data = await DataAsync(id, widgetId, f, ct);
        var w = await LoadWidgetAsync(id, widgetId);
        await Db.InTransactionAsync(() => audit.WriteAsync("EXPORT", Entity, id, after: new { format = "CSV", widgetId, w.Title,
            dataset = data.Result.Dataset, rows = data.Result.RowCount, data.Result.Truncated, filters = f, withCodes }, ct: ct), ct: ct);
        return new CsvFile($"{FileSafe(w.Title)}.csv", StudioService.Csv(data.Result, withCodes));
    }

    // ------------------------------------------------------------------------------------------------------------------ home

    public async Task<long?> HomeAsync(CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        return await ScalarAsync<long?>($"""
            SELECT h.DashboardId FROM rpt.DashboardHome h JOIN rpt.Dashboard d ON d.Id = h.DashboardId
            WHERE h.UserId = @UserId AND d.IsDeleted = 0 AND ({VisibleSql("d")});
            """, await VisibleArgsAsync(ct));
    }

    /// <summary>The caller's own preference (any dashboard they can see, or none). Not business data: not audited.</summary>
    public async Task<long?> SetHomeAsync(DashboardHomeRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportView);
        if (r.DashboardId is { } id) await LoadAsync(id);
        await Db.InTransactionAsync(async () =>
        {
            await ExecAsync("DELETE FROM rpt.DashboardHome WHERE UserId = @UserId;", new { me.UserId });
            if (r.DashboardId is { } d)
                await ExecAsync("""
                    INSERT INTO rpt.DashboardHome (TenantId, UserId, DashboardId, CreatedBy) VALUES (@TenantId, @UserId, @d, @UserId);
                    """, new { me.TenantId, me.UserId, d });
        }, ct: ct);
        return r.DashboardId;
    }

    // ------------------------------------------------------------------------------------------------------------------ validation

    private sealed record Head(string Name, string? Description, string Visibility);
    internal sealed record ValidWidget(string Title, string Type, long? SavedReportId, string? DatasetCode, string? DefinitionJson, DashboardVisual Visual,
        int X, int Y, int W, int H);

    private static Head ReadHead(DashboardRequest r) => new(Input.Text(r.Name, "name", 200), Input.Optional(r.Description, "description", 1000),
        Input.OneOf(string.Equals(r.Visibility?.Trim(), "SHARED", StringComparison.OrdinalIgnoreCase) ? All : r.Visibility ?? Private, "visibility",
            Visibilities));

    private async Task<List<ValidWidget>> ValidateWidgetsAsync(IReadOnlyList<DashboardWidgetRequest>? list, string visibility, CancellationToken ct)
    {
        list ??= [];
        if (list.Count > MaxWidgets) throw ValidationException.For("widgets", $"Tối đa {MaxWidgets} widget.");
        var result = new List<ValidWidget>();
        foreach (var (w, i) in list.Select((w, i) => (w, i)))
            result.Add(await ValidateWidgetAsync(w ?? throw ValidationException.For($"widgets[{i}]", "Thiếu widget."), $"widgets[{i}]", visibility, ct));
        return result;
    }

    /// <summary>Source (saved report the caller can see, or an inline query compiled by the studio), visual config, grid. <paramref name="visibility"/>
    /// SHARED requires a SHARED saved report (a private one would not open for the viewers); null = preview.</summary>
    private async Task<ValidWidget> ValidateWidgetAsync(DashboardWidgetRequest w, string field, string? visibility, CancellationToken ct)
    {
        var title = Input.Text(w.Title, $"{field}.title", 200);
        var type = Input.OneOf(w.Type, $"{field}.type", DashboardVisuals.Types);
        StudioDataset ds;
        StudioCompiler.Plan plan;
        string? datasetCode = null, definition = null;
        if (w.SavedReportId is { } reportId)
        {
            if (w.Query is not null) throw ValidationException.For($"{field}.query", "Chọn báo cáo đã lưu HOẶC truy vấn, không cả hai.");
            SavedReportDto report;
            try { report = await studio.GetAsync(reportId, ct); }
            catch (NotFoundException) { throw ValidationException.For($"{field}.savedReportId", "Báo cáo đã lưu không tồn tại hoặc bạn không xem được."); }
            if (visibility is Targeted or All && report.Visibility != "SHARED")
                throw ValidationException.For($"{field}.savedReportId", "Dashboard chia sẻ chỉ dùng báo cáo đã chia sẻ.");
            ds = await studio.ResolveDatasetAsync(report.Dataset, ct);
            plan = StudioCompiler.Compile(ds, ToRequest(ds.Code, JsonSerializer.Serialize(report.Definition, Json)));
        }
        else
        {
            if (w.Query is null) throw ValidationException.For($"{field}.query", "Chọn báo cáo đã lưu hoặc nhập truy vấn.");
            ds = await studio.ResolveDatasetAsync(w.Query.Dataset, ct);
            permissions.Ensure(ds.Permission);
            try { plan = StudioCompiler.Compile(ds, w.Query); }
            catch (ValidationException e) { throw Prefix(e, $"{field}.query"); }
            datasetCode = ds.Code;
            definition = JsonSerializer.Serialize(plan.Definition, Json);
        }
        if (plan.Definition.Filters.Count > MaxWidgetFilters)
            throw ValidationException.For($"{field}.query.filters", $"Widget tối đa {MaxWidgetFilters} điều kiện lọc (còn chỗ cho bộ lọc dashboard).");
        var visual = DashboardVisuals.Validate(type, w.Visual, plan.Columns, ds, $"{field}.visual");

        var x = Input.Required(w.X, $"{field}.x");
        var y = Input.Required(w.Y, $"{field}.y");
        var width = Input.Required(w.W, $"{field}.w");
        var height = Input.Required(w.H, $"{field}.h");
        if (x is < 0 or > 11) throw ValidationException.For($"{field}.x", "Cột 0 – 11.");
        if (width is < 1 or > 12 || x + width > 12) throw ValidationException.For($"{field}.w", "Rộng 1 – 12 cột, không vượt lưới 12 cột.");
        if (y is < 0 or > 500) throw ValidationException.For($"{field}.y", "Hàng 0 – 500.");
        if (height is < 1 or > 12) throw ValidationException.For($"{field}.h", "Cao 1 – 12 hàng.");
        return new ValidWidget(title, type, w.SavedReportId, datasetCode, definition, visual, x, y, width, height);
    }

    private static ValidationException Prefix(ValidationException e, string prefix) =>
        new(e.Message, (e.Details ?? new Dictionary<string, string[]>()).ToDictionary(kv => $"{prefix}.{kv.Key}", kv => kv.Value));

    // ------------------------------------------------------------------------------------------------------------------ run

    private async Task<(StudioDataset Ds, StudioQueryRequest Request)> SourceAsync(long? savedReportId, string? datasetCode, string? definitionJson,
        CancellationToken ct)
    {
        if (savedReportId is { } id)
        {
            var report = await studio.GetAsync(id, ct);   // the viewer must see the report (owner or SHARED, dataset permission)
            var ds = await studio.ResolveDatasetAsync(report.Dataset, ct);
            return (ds, ToRequest(ds.Code, JsonSerializer.Serialize(report.Definition, Json)));
        }
        var inline = await studio.ResolveDatasetAsync(datasetCode, ct);
        return (inline, ToRequest(inline.Code, definitionJson!));
    }

    /// <summary>Adds the dashboard filters the dataset can take, then runs the studio query as the viewer.</summary>
    internal async Task<DashboardWidgetDataDto> RunAsync(StudioDataset ds, StudioQueryRequest request, DashboardVisual visual, DashboardFilter f,
        CancellationToken ct)
    {
        if (f.From is { } a && f.To is { } b && a > b) throw ValidationException.For("from", "Từ ngày phải trước đến ngày.");
        var (filters, applied, ignored) = Merge(ds, visual, request.Filters ?? [], f);
        var result = await studio.QueryAsync(request with { Filters = filters }, ct);
        DashboardComparisonDto? comparison = null;
        if (visual.ComparePrevious)
        {
            if (f is not { From: { } from, To: { } to }) comparison = new DashboardComparisonDto("NO_DATE_RANGE");
            else if (DashboardVisuals.DateColumn(ds, visual) is null) comparison = new DashboardComparisonDto("NOT_APPLICABLE");
            else
            {
                // Same query, same viewer scope, on the range of the same length just before (ADR-084).
                var (prevFrom, prevTo) = PreviousPeriod(from, to);
                var (prevFilters, _, _) = Merge(ds, visual, request.Filters ?? [], f with { From = prevFrom, To = prevTo });
                var previous = await studio.QueryAsync(request with { Filters = prevFilters }, ct);
                var current = KpiValue(result, visual);
                var before = KpiValue(previous, visual);
                comparison = new DashboardComparisonDto("OK", from, to, prevFrom, prevTo, current, before,
                    current is { } cur && before is { } prev && prev != 0 ? Math.Round((cur - prev) / Math.Abs(prev) * 100m, 2) : null);
            }
        }
        Targets.TargetComparisonDto? target = null;
        if (visual.TargetMetric is { } metric && targets.CanView)
        {
            // ADR-102: the card's own value vs the approved target of the metric for the dashboard range / project / legal entity (viewer's scope).
            var scope = await access.ForPermissionAsync(ds.Permission, ct);
            target = await targets.CompareAsync(metric, f.From, f.To, f.ProjectId, f.LegalEntityId, scope, KpiValue(result, visual));
        }
        return new DashboardWidgetDataDto(result, visual, applied, ignored, comparison, target);
    }

    /// <summary>The period of the same number of days ending the day before <paramref name="from"/>.</summary>
    internal static (DateOnly From, DateOnly To) PreviousPeriod(DateOnly from, DateOnly to)
    {
        var days = to.DayNumber - from.DayNumber + 1;
        var prevTo = from.AddDays(-1);
        return (prevTo.AddDays(1 - days), prevTo);
    }

    private static decimal? KpiValue(StudioResultDto r, DashboardVisual v)
    {
        var key = v.Measures.FirstOrDefault();
        var i = r.Columns.ToList().FindIndex(c => c.Key == key);
        if (i < 0 || r.Rows.Count == 0) return null;
        return r.Rows[0][i] is { } x ? Convert.ToDecimal(x, CultureInfo.InvariantCulture) : null;
    }

    internal static (List<StudioFilter> Filters, List<string> Applied, List<string> Ignored) Merge(StudioDataset ds, DashboardVisual visual,
        IReadOnlyList<StudioFilter> own, DashboardFilter f)
    {
        var filters = own.ToList();
        var applied = new List<string>();
        var ignored = new List<string>();
        static JsonElement V(object o) => JsonSerializer.SerializeToElement(o);
        static string D(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (f.From is not null || f.To is not null)
        {
            if (DashboardVisuals.DateColumn(ds, visual) is { } col)
            {
                filters.Add(f switch
                {
                    { From: { } from, To: { } to } => new StudioFilter(col, "between", V(new[] { D(from), D(to) })),
                    { From: { } from } => new StudioFilter(col, "gte", V(D(from))),
                    _ => new StudioFilter(col, "lte", V(D(f.To!.Value))),
                });
                applied.Add("DATE");
            }
            else ignored.Add("DATE");
        }
        if (f.ProjectId is { } p)
        {
            if (ds.Find("ProjectId") is not null) { filters.Add(new StudioFilter("ProjectId", "eq", V(p))); applied.Add("PROJECT"); }
            else ignored.Add("PROJECT");
        }
        if (f.LegalEntityId is { } le)
        {
            if (ds.Find("LegalEntityId") is not null) { filters.Add(new StudioFilter("LegalEntityId", "eq", V(le))); applied.Add("LEGAL_ENTITY"); }
            else ignored.Add("LEGAL_ENTITY");
        }
        return (filters, applied, ignored);
    }

    /// <summary>The stored definition (or a saved report's) as a studio request – read by name so new studio fields keep their defaults.</summary>
    private static StudioQueryRequest ToRequest(string dataset, string definitionJson) =>
        (JsonSerializer.Deserialize<StudioQueryRequest>(definitionJson, Json) ?? throw new InvalidOperationException("Empty widget definition."))
        with { Dataset = dataset };

    // ------------------------------------------------------------------------------------------------------------------ persistence

    private sealed record DashRow(long Id, string DashboardName, string? Description, string Visibility, long OwnerUserId, string? TemplateCode,
        long? SourceDashboardId, DateTime CreatedAt, DateTime? UpdatedAt, byte[] RowVersion);
    private sealed record SummaryRow(long Id, string DashboardName, string? Description, string Visibility, long OwnerUserId, string? TemplateCode,
        DateTime CreatedAt, DateTime? UpdatedAt, int WidgetCount, bool IsHome);
    private sealed record WidgetRow(long Id, string Title, string WidgetType, long? SavedReportId, string? DatasetCode, string? DefinitionJson,
        string VisualJson, short GridX, short GridY, short GridW, short GridH);

    private bool CanUse(string? dataset) => StudioCatalogue.Find(dataset) is { } ds && permissions.Has(ds.Permission);

    private async Task<DashRow> LoadAsync(long id)
    {
        var row = await FirstAsync<DashRow>("""
            SELECT Id, DashboardName, Description, Visibility, OwnerUserId, TemplateCode, SourceDashboardId, CreatedAt, UpdatedAt, RowVersion
            FROM rpt.Dashboard WHERE Id = @id AND IsDeleted = 0;
            """, new { id });
        return row is not null && await CanSeeAsync(row) ? row : throw new NotFoundException("Dashboard", id);
    }

    private async Task<DashRow> LoadOwnAsync(long id)
    {
        var row = await LoadAsync(id);
        return row.OwnerUserId == me.UserId ? row
            : throw new AccessDeniedException("RPT_DASHBOARD_NOT_OWNER", "Chỉ người tạo dashboard được sửa hoặc xóa; bạn có thể tạo bản sao.");
    }

    private async Task<List<WidgetRow>> WidgetsAsync(long id) => (await QueryAsync<WidgetRow>("""
        SELECT Id, Title, WidgetType, SavedReportId, DatasetCode, DefinitionJson, VisualJson, GridX, GridY, GridW, GridH
        FROM rpt.DashboardWidget WHERE DashboardId = @id ORDER BY SortOrder;
        """, new { id })).ToList();

    private async Task<WidgetRow> LoadWidgetAsync(long id, long widgetId) =>
        await FirstAsync<WidgetRow>("""
            SELECT Id, Title, WidgetType, SavedReportId, DatasetCode, DefinitionJson, VisualJson, GridX, GridY, GridW, GridH
            FROM rpt.DashboardWidget WHERE DashboardId = @id AND Id = @widgetId;
            """, new { id, widgetId }) ?? throw new NotFoundException("Widget", widgetId);

    /// <summary>Layout for every viewer; the source definition only when the viewer may use it (else Accessible = false, no definition).</summary>
    private async Task<DashboardWidgetDto> WidgetDtoAsync(WidgetRow w, CancellationToken ct)
    {
        var visual = DashboardVisuals.Read(w.VisualJson);
        if (w.SavedReportId is { } rid)
        {
            try
            {
                var report = await studio.GetAsync(rid, ct);
                var ds = StudioCompiler.Dataset(report.Dataset);
                return new DashboardWidgetDto(w.Id, w.Title, w.WidgetType, rid, report.Name, ds.Code, ds.Name, report.Definition, visual,
                    w.GridX, w.GridY, w.GridW, w.GridH, true, DashboardVisuals.Applicable(ds, visual));
            }
            catch (NotFoundException)
            {
                return new DashboardWidgetDto(w.Id, w.Title, w.WidgetType, rid, null, null, null, null, visual, w.GridX, w.GridY, w.GridW, w.GridH, false, []);
            }
        }
        var inline = StudioCatalogue.Find(w.DatasetCode);
        var ok = inline is not null && permissions.Has(inline.Permission);
        return new DashboardWidgetDto(w.Id, w.Title, w.WidgetType, null, null, w.DatasetCode, inline?.Name,
            ok ? JsonSerializer.Deserialize<StudioDefinition>(w.DefinitionJson!, Json) : null, visual, w.GridX, w.GridY, w.GridW, w.GridH, ok,
            ok ? DashboardVisuals.Applicable(inline!, visual) : []);
    }

    private async Task<long> InsertAsync(Head head, List<ValidWidget> widgets, string? templateCode, long? sourceId, object auditExtra, CancellationToken ct,
        IReadOnlyList<DashboardShareDto>? shares = null) =>
        await Db.InTransactionAsync(async () =>
        {
            long id;
            try
            {
                id = await ScalarAsync<long>("""
                    INSERT INTO rpt.Dashboard (TenantId, DashboardName, Description, OwnerUserId, Visibility, TemplateCode, SourceDashboardId, CreatedBy)
                    OUTPUT INSERTED.Id
                    VALUES (@TenantId, @Name, @Description, @UserId, @Visibility, @templateCode, @sourceId, @UserId);
                    """, new { me.TenantId, head.Name, head.Description, me.UserId, head.Visibility, templateCode, sourceId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException("Bạn đã có dashboard cùng tên.", "RPT_DASHBOARD_EXISTS");
            }
            await InsertWidgetsAsync(id, widgets);
            await ReplaceSharesAsync(id, shares ?? []);
            await audit.WriteAsync("CREATE", Entity, id,
                after: new { head.Name, head.Visibility, shares = (shares ?? []).Select(x => new { x.TargetType, x.TargetId }).ToList(), extra = auditExtra,
                    widgets = widgets.Select(AuditWidget).ToList() }, ct: ct);
            return id;
        }, ct: ct);

    private async Task InsertWidgetsAsync(long id, List<ValidWidget> widgets)
    {
        foreach (var (w, i) in widgets.Select((w, i) => (w, i)))
            await ExecAsync("""
                INSERT INTO rpt.DashboardWidget (TenantId, DashboardId, Title, WidgetType, SavedReportId, DatasetCode, DefinitionJson, VisualJson,
                    GridX, GridY, GridW, GridH, SortOrder, CreatedBy)
                VALUES (@TenantId, @id, @Title, @Type, @SavedReportId, @DatasetCode, @DefinitionJson, @VisualJson, @X, @Y, @W, @H, @i, @UserId);
                """, new { me.TenantId, id, w.Title, w.Type, w.SavedReportId, w.DatasetCode, w.DefinitionJson,
                VisualJson = DashboardVisuals.Serialize(w.Visual), w.X, w.Y, w.W, w.H, i, me.UserId });
    }

    private static object AuditWidget(ValidWidget w) => new { w.Title, w.Type, w.SavedReportId, w.DatasetCode, definition = w.DefinitionJson };
    private static object AuditWidget(WidgetRow w) => new { w.Title, Type = w.WidgetType, w.SavedReportId, w.DatasetCode, definition = w.DefinitionJson };

    /// <summary>The name, or the name with " (2)", " (3)"… when the caller already has a dashboard so named (copies and templates only).</summary>
    private async Task<string> FreeNameAsync(string name)
    {
        var taken = (await QueryAsync<string>("""
            SELECT DashboardName FROM rpt.Dashboard WHERE OwnerUserId = @UserId AND IsDeleted = 0 AND DashboardName LIKE @prefix ESCAPE '\';
            """, new { me.UserId, prefix = StudioCompiler.EscapeLike(name) + "%" })).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(name)) return name;
        for (var n = 2; n < 1000; n++)
        {
            var candidate = $"{Trim200(name, 190)} ({n})";
            if (!taken.Contains(candidate)) return candidate;
        }
        throw new ConflictException("Bạn đã có dashboard cùng tên.", "RPT_DASHBOARD_EXISTS");
    }

    private static string Trim200(string s, int max = 200) => s.Length > max ? s[..max] : s;

    private static string FileSafe(string name)
    {
        var safe = new string(name.Select(ch => char.IsLetterOrDigit(ch) || ch is ' ' or '-' or '_' ? ch : '_').ToArray()).Trim();
        return safe.Length == 0 ? "widget" : safe.Length > 100 ? safe[..100] : safe;
    }

    // ------------------------------------------------------------------------------------------------------------------ targeted sharing (ADR-096)

    public async Task<DashboardShareTargetsDto> ShareTargetsAsync(CancellationToken ct = default)
    {
        permissions.Ensure(ReportingPermissions.ReportManage);
        return new DashboardShareTargetsDto(await audience.RolesAsync(ct), await audience.DepartmentsAsync(ct));
    }

    private (IReadOnlyList<long> Roles, IReadOnlyList<long> Departments)? _audience;

    private async Task<(IReadOnlyList<long> Roles, IReadOnlyList<long> Departments)> ViewerAsync(CancellationToken ct) =>
        _audience ??= (await audience.RoleIdsAsync(me.UserId, ct), await audience.DepartmentIdsAsync(me.UserId, ct));

    /// <summary>Owner, SHARED_ALL, or SHARED_TARGETED naming the viewer, one of the viewer's roles or the viewer's department.</summary>
    private static string VisibleSql(string d) => $"""
        {d}.OwnerUserId = @UserId OR {d}.Visibility = 'SHARED_ALL'
        OR ({d}.Visibility = 'SHARED_TARGETED' AND EXISTS (SELECT 1 FROM rpt.DashboardShare s WHERE s.DashboardId = {d}.Id AND (
              (s.TargetType = 'USER' AND s.TargetId = @UserId)
           OR (s.TargetType = 'ROLE' AND s.TargetId IN (SELECT CAST([value] AS bigint) FROM {SqlCompat.OpenJson("@roleIds")} j))
           OR (s.TargetType = 'DEPARTMENT' AND s.TargetId IN (SELECT CAST([value] AS bigint) FROM {SqlCompat.OpenJson("@departmentIds")} j)))))
        """;

    private async Task<object> VisibleArgsAsync(CancellationToken ct)
    {
        var (roles, departments) = await ViewerAsync(ct);
        return new { me.UserId, roleIds = JsonSerializer.Serialize(roles), departmentIds = JsonSerializer.Serialize(departments) };
    }

    private async Task<bool> CanSeeAsync(DashRow row)
    {
        if (row.OwnerUserId == me.UserId || row.Visibility == All) return true;
        if (row.Visibility != Targeted) return false;
        var (roles, departments) = await ViewerAsync(default);
        return await ScalarAsync<int>("""
            SELECT COUNT(*) FROM rpt.DashboardShare WHERE DashboardId = @Id AND (
                (TargetType = 'USER' AND TargetId = @UserId) OR (TargetType = 'ROLE' AND TargetId IN @roles)
                OR (TargetType = 'DEPARTMENT' AND TargetId IN @departments));
            """, new { row.Id, me.UserId, roles = roles.DefaultIfEmpty(-1).ToArray(), departments = departments.DefaultIfEmpty(-1).ToArray() }) > 0;
    }

    private async Task<List<DashboardShareDto>> SharesAsync(long id, CancellationToken ct)
    {
        var rows = (await QueryAsync<(string TargetType, long TargetId)>(
            "SELECT TargetType, TargetId FROM rpt.DashboardShare WHERE DashboardId = @id ORDER BY TargetType, TargetId;", new { id })).ToList();
        if (rows.Count == 0) return [];
        var userNames = await OwnerNamesAsync(rows.Where(r => r.TargetType == "USER").Select(r => r.TargetId), ct);
        var roles = rows.Any(r => r.TargetType == "ROLE") ? (await audience.RolesAsync(ct)).ToDictionary(x => x.Id, x => x.Name) : [];
        var departments = rows.Any(r => r.TargetType == "DEPARTMENT") ? (await audience.DepartmentsAsync(ct)).ToDictionary(x => x.Id, x => x.Name) : [];
        return rows.Select(r => new DashboardShareDto(r.TargetType, r.TargetId, r.TargetType switch
        {
            "USER" => userNames.GetValueOrDefault(r.TargetId),
            "ROLE" => roles.GetValueOrDefault(r.TargetId),
            _ => departments.GetValueOrDefault(r.TargetId),
        })).ToList();
    }

    /// <summary>SHARED_TARGETED needs 1..100 targets that exist in the tenant (active internal users, roles, active departments); other levels none.</summary>
    private async Task<List<DashboardShareDto>> ValidateSharesAsync(string visibility, IReadOnlyList<DashboardShareDto>? shares, CancellationToken ct)
    {
        var list = (shares ?? []).ToList();
        if (visibility != Targeted)
        {
            if (list.Count > 0) throw ValidationException.For("shares", "Chỉ khi chia sẻ có chọn lọc mới chọn người / vai trò / phòng ban.");
            return [];
        }
        if (list.Count == 0) throw ValidationException.For("shares", "Chọn ít nhất một người, vai trò hoặc phòng ban được xem.");
        if (list.Count > MaxShares) throw ValidationException.For("shares", $"Tối đa {MaxShares} người / vai trò / phòng ban.");
        var result = new List<DashboardShareDto>();
        foreach (var (x, i) in list.Select((x, i) => (x, i)))
        {
            var type = Input.OneOf(x?.TargetType, $"shares[{i}].targetType", ShareTypes);
            var targetId = Input.Required(x!.TargetId, $"shares[{i}].targetId");
            if (!result.Any(r => r.TargetType == type && r.TargetId == targetId)) result.Add(new DashboardShareDto(type, targetId));
        }
        var userIds = result.Where(r => r.TargetType == "USER").Select(r => r.TargetId!.Value).ToList();
        if (userIds.Count > 0)
        {
            var ok = (await users.GetUsersAsync(userIds, ct)).Where(u => u.IsActive && u.UserType == "INTERNAL").Select(u => u.Id).ToHashSet();
            var bad = userIds.FirstOrDefault(u => !ok.Contains(u));
            if (bad != 0) throw ValidationException.For("shares", $"Người dùng #{bad} không tồn tại hoặc không phải người dùng nội bộ đang hoạt động.");
        }
        if (result.Any(r => r.TargetType == "ROLE"))
        {
            var roles = (await audience.RolesAsync(ct)).Select(x => x.Id).ToHashSet();
            if (result.FirstOrDefault(r => r.TargetType == "ROLE" && !roles.Contains(r.TargetId!.Value)) is { } bad)
                throw ValidationException.For("shares", $"Vai trò #{bad.TargetId} không tồn tại.");
        }
        if (result.Any(r => r.TargetType == "DEPARTMENT"))
        {
            var departments = (await audience.DepartmentsAsync(ct)).Select(x => x.Id).ToHashSet();
            if (result.FirstOrDefault(r => r.TargetType == "DEPARTMENT" && !departments.Contains(r.TargetId!.Value)) is { } bad)
                throw ValidationException.For("shares", $"Phòng ban #{bad.TargetId} không tồn tại hoặc ngừng hoạt động.");
        }
        return result;
    }

    private async Task ReplaceSharesAsync(long id, IReadOnlyList<DashboardShareDto> shares)
    {
        await ExecAsync("DELETE FROM rpt.DashboardShare WHERE DashboardId = @id;", new { id });
        foreach (var x in shares)
            await ExecAsync("""
                INSERT INTO rpt.DashboardShare (TenantId, DashboardId, TargetType, TargetId, CreatedBy) VALUES (@TenantId, @id, @TargetType, @TargetId, @UserId);
                """, new { me.TenantId, id, x.TargetType, x.TargetId, me.UserId });
    }

    private async Task<Dictionary<long, string>> OwnerNamesAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return list.Count == 0 ? [] : (await users.GetUsersAsync(list, ct)).ToDictionary(u => u.Id, u => u.FullName);
    }
}
