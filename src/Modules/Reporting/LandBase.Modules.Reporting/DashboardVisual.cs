using System.Text.Json;
using LandBase.SharedKernel;

namespace LandBase.Modules.Reporting;

/// <summary>
/// The visualisation config of a dashboard widget (ADR-077), normalised and checked against the compiled query of its source: every key it names
/// must be a dimension / measure of that query, and the shape must suit the chart type. Unknown properties are refused (no free-form JSON stored).
/// </summary>
/// <param name="ComparePrevious">KPI only (ADR-084): also compute the value for the previous period of the same length as the dashboard date range.</param>
/// <param name="TargetMetric">KPI only (ADR-102): dictionary metric whose approved target the value is compared with (its dataset must match).</param>
public sealed record DashboardVisual(string? X, string? Series, IReadOnlyList<string> Measures, string Orientation, bool Stacked, bool Area,
    bool Donut, string GoodWhen, string? DateColumn, bool ComparePrevious = false, string? TargetMetric = null);

internal static class DashboardVisuals
{
    public static readonly string[] Types = ["KPI", "BAR", "LINE", "PIE", "TABLE"];
    private const int MaxJson = 4000;
    private static readonly string[] Known = ["x", "series", "measures", "orientation", "stacked", "area", "donut", "goodWhen", "dateColumn", "comparePrevious", "targetMetric"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static bool IsTime(StudioResultColumnDto c) => c.Type is StudioType.Date or StudioType.Month;

    /// <summary>Checks <paramref name="raw"/> for a widget of <paramref name="type"/> whose query yields <paramref name="columns"/> over
    /// <paramref name="ds"/>; returns the normalised config. Errors name <paramref name="field"/>.</summary>
    public static DashboardVisual Validate(string type, JsonElement? raw, IReadOnlyList<StudioResultColumnDto> columns, StudioDataset ds, string field)
    {
        var v = raw is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } e ? e : JsonDocument.Parse("{}").RootElement;
        if (v.ValueKind != JsonValueKind.Object) throw ValidationException.For(field, "Cấu hình hiển thị phải là đối tượng JSON.");
        if (v.GetRawText().Length > MaxJson) throw ValidationException.For(field, $"Cấu hình hiển thị tối đa {MaxJson} ký tự.");
        foreach (var p in v.EnumerateObject())
            if (!Known.Contains(p.Name)) throw ValidationException.For($"{field}.{p.Name}", "Thuộc tính cấu hình không được hỗ trợ.");

        string? Str(string name)
        {
            if (!v.TryGetProperty(name, out var p) || p.ValueKind == JsonValueKind.Null) return null;
            if (p.ValueKind != JsonValueKind.String) throw ValidationException.For($"{field}.{name}", "Cần chuỗi.");
            var s = p.GetString()!.Trim();
            return s.Length == 0 ? null : s;
        }
        bool Bool(string name)
        {
            if (!v.TryGetProperty(name, out var p) || p.ValueKind == JsonValueKind.Null) return false;
            return p.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => throw ValidationException.For($"{field}.{name}", "Cần true / false."),
            };
        }

        var dims = columns.Where(c => c.Kind == "DIMENSION").ToList();
        var meas = columns.Where(c => c.Kind == "MEASURE").ToList();
        StudioResultColumnDto? Dim(string? key, string name) =>
            key is null ? null : dims.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase))
                ?? throw ValidationException.For($"{field}.{name}", $"'{key}' không phải chiều của truy vấn.");

        var measures = new List<string>();
        if (v.TryGetProperty("measures", out var mp) && mp.ValueKind != JsonValueKind.Null)
        {
            if (mp.ValueKind != JsonValueKind.Array || mp.GetArrayLength() > 10) throw ValidationException.For($"{field}.measures", "Danh sách tối đa 10 chỉ số.");
            foreach (var (m, i) in mp.EnumerateArray().Select((m, i) => (m, i)))
            {
                var key = m.ValueKind == JsonValueKind.String ? m.GetString() : null;
                var c = meas.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase))
                    ?? throw ValidationException.For($"{field}.measures[{i}]", $"'{key}' không phải chỉ số của truy vấn.");
                if (measures.Contains(c.Key)) throw ValidationException.For($"{field}.measures[{i}]", "Chỉ số bị lặp.");
                measures.Add(c.Key);
            }
        }
        if (measures.Count == 0) measures.AddRange(meas.Select(c => c.Key));

        var orientation = (Str("orientation") ?? "VERTICAL").ToUpperInvariant();
        if (orientation is not ("VERTICAL" or "HORIZONTAL")) throw ValidationException.For($"{field}.orientation", "VERTICAL hoặc HORIZONTAL.");
        var goodWhen = (Str("goodWhen") ?? "UP").ToUpperInvariant();
        if (goodWhen is not ("UP" or "DOWN")) throw ValidationException.For($"{field}.goodWhen", "UP hoặc DOWN.");

        string? dateColumn = null;
        if (Str("dateColumn") is { } dc)
        {
            var c = ds.Find(dc);
            if (c is null || c.Type != StudioType.Date) throw ValidationException.For($"{field}.dateColumn", $"'{dc}' không phải cột ngày của bộ dữ liệu.");
            dateColumn = c.Key;
        }

        var x = Dim(Str("x"), "x");
        var series = Dim(Str("series"), "series");
        var stacked = Bool("stacked");
        var area = Bool("area");
        var donut = Bool("donut");
        var compare = Bool("comparePrevious");
        if (compare)
        {
            if (type != "KPI") throw ValidationException.For($"{field}.comparePrevious", "So kỳ trước chỉ dùng cho thẻ KPI.");
            if (dims.Count != 0) throw ValidationException.For($"{field}.comparePrevious", "So kỳ trước cần thẻ KPI không có chiều (một con số).");
            if (dateColumn is null && ds.Columns.All(c => c.Type != StudioType.Date || c.CustomEntity is not null))
                throw ValidationException.For($"{field}.comparePrevious", "Bộ dữ liệu không có cột ngày – không so được với kỳ trước.");
        }

        string? targetMetric = null;
        if (Str("targetMetric") is { } tm)
        {
            targetMetric = tm.ToUpperInvariant();
            if (type != "KPI") throw ValidationException.For($"{field}.targetMetric", "So với kế hoạch chỉ dùng cho thẻ KPI.");
            if (dims.Count != 0) throw ValidationException.For($"{field}.targetMetric", "So với kế hoạch cần thẻ KPI không có chiều (một con số).");
            if (!Targets.TargetService.Targetable.TryGetValue(targetMetric, out var dsCode))
                throw ValidationException.For($"{field}.targetMetric", "Chỉ số không đặt chỉ tiêu được.");
            if (!string.Equals(dsCode, ds.Code, StringComparison.OrdinalIgnoreCase))
                throw ValidationException.For($"{field}.targetMetric", $"Chỉ tiêu {targetMetric} chỉ so với widget trên bộ dữ liệu {dsCode}.");
        }

        switch (type)
        {
            case "KPI":
                if (meas.Count == 0) throw ValidationException.For(field, "Thẻ KPI cần một chỉ số.");
                if (measures.Count != 1) throw ValidationException.For($"{field}.measures", "Thẻ KPI hiển thị đúng một chỉ số.");
                if (dims.Count > 1 || (dims.Count == 1 && !IsTime(dims[0])))
                    throw ValidationException.For(field, "Thẻ KPI: không có chiều, hoặc một chiều ngày / tháng (để so kỳ trước và vẽ xu hướng).");
                if (series is not null) throw ValidationException.For($"{field}.series", "Thẻ KPI không có nhóm.");
                x = dims.FirstOrDefault();
                break;
            case "BAR":
            case "LINE":
                if (meas.Count == 0) throw ValidationException.For(field, "Biểu đồ cần ít nhất một chỉ số.");
                if (dims.Count is < 1 or > 2) throw ValidationException.For(field, "Biểu đồ cột / đường cần 1 hoặc 2 chiều.");
                x ??= dims[0];
                if (dims.Count == 2)
                {
                    series ??= dims.First(d => d != x);
                    if (series == x) throw ValidationException.For($"{field}.series", "Chiều nhóm phải khác trục.");
                    if (measures.Count != 1) throw ValidationException.For($"{field}.measures", "Khi có chiều nhóm, chỉ hiển thị một chỉ số.");
                }
                else if (series is not null) throw ValidationException.For($"{field}.series", "Truy vấn chỉ có một chiều.");
                if (type == "LINE" && !IsTime(x)) throw ValidationException.For($"{field}.x", "Biểu đồ đường cần trục ngày hoặc tháng.");
                break;
            case "PIE":
                if (dims.Count != 1 || meas.Count == 0) throw ValidationException.For(field, "Biểu đồ tròn cần đúng một chiều và một chỉ số.");
                if (measures.Count != 1) throw ValidationException.For($"{field}.measures", "Biểu đồ tròn hiển thị đúng một chỉ số.");
                if (series is not null) throw ValidationException.For($"{field}.series", "Biểu đồ tròn không có nhóm.");
                x = dims[0];
                break;
            case "TABLE":
                if (x is not null || series is not null) throw ValidationException.For(field, "Bảng không có trục / nhóm.");
                break;
            default:
                throw ValidationException.For(field, $"Loại widget: {string.Join(", ", Types)}.");
        }

        return new DashboardVisual(x?.Key, series?.Key, measures, type == "BAR" ? orientation : "VERTICAL", type is "BAR" or "LINE" && stacked,
            type == "LINE" && area, type == "PIE" && donut, goodWhen, dateColumn, compare, targetMetric);
    }

    public static string Serialize(DashboardVisual v) => JsonSerializer.Serialize(v, Json);
    public static DashboardVisual Read(string json) =>
        JsonSerializer.Deserialize<DashboardVisual>(json, Json) ?? throw new InvalidOperationException("Widget without visual config.");

    /// <summary>The dataset column the dashboard date range applies to: the widget's own choice, else the dataset's declared business date
    /// (ADR-096 – never "the first DATE column"); null = not applicable.</summary>
    public static string? DateColumn(StudioDataset ds, DashboardVisual v) => v.DateColumn ?? ds.DefaultDateColumn;

    /// <summary>Which dashboard-level filters apply to a widget over <paramref name="ds"/>: DATE (a date column), PROJECT, LEGAL_ENTITY.</summary>
    public static IReadOnlyList<string> Applicable(StudioDataset ds, DashboardVisual v)
    {
        var list = new List<string>();
        if (DateColumn(ds, v) is not null) list.Add("DATE");
        if (ds.Find("ProjectId") is not null) list.Add("PROJECT");
        if (ds.Find("LegalEntityId") is not null) list.Add("LEGAL_ENTITY");
        return list;
    }
}
