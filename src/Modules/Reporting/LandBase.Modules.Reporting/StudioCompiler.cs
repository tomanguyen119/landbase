using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Reporting;

public sealed record StudioMeasure(string? Column, string? Agg);
public sealed record StudioFilter(string? Column, string? Op, JsonElement? Value);
public sealed record StudioSort(string? Key, string? Dir);
/// <summary>A studio query (ADR-073): dataset code plus whitelisted column keys only. Limit 1–5000 (default 1000).</summary>
public sealed record StudioQueryRequest(string? Dataset, IReadOnlyList<string>? Dimensions, IReadOnlyList<StudioMeasure>? Measures,
    IReadOnlyList<StudioFilter>? Filters, IReadOnlyList<StudioSort>? Sort, int? Limit);

/// <summary>The definition as stored with a saved report: the validated, normalised request without the dataset.</summary>
public sealed record StudioDefinition(IReadOnlyList<string> Dimensions, IReadOnlyList<StudioMeasure> Measures, IReadOnlyList<StudioFilter> Filters,
    IReadOnlyList<StudioSort> Sort, int Limit);

public sealed record StudioResultColumnDto(string Key, string Label, string Type, string Kind);

/// <summary>
/// Turns a request into parameterised SQL over one dataset's view (pure; unit-tested). Every identifier in the SQL comes from the catalogue;
/// every value is a parameter. Anything outside the whitelist is a 400 (VALIDATION_ERROR) naming the field.
/// </summary>
internal static partial class StudioCompiler
{
    public const int MaxLimit = 5000, DefaultLimit = 1000, MaxDimensions = 6, MaxMeasures = 10, MaxFilters = 20, MaxSorts = 3, MaxInValues = 200;
    private static readonly string[] Aggs = ["sum", "avg", "count"];

    internal sealed record Plan(StudioDataset Dataset, StudioDefinition Definition, IReadOnlyList<StudioResultColumnDto> Columns, string Select,
        string Where, string GroupBy, string OrderBy, Dictionary<string, object?> Parameters);

    public static StudioDataset Dataset(string? code) =>
        StudioCatalogue.Find(code) ?? throw ValidationException.For("dataset", "Bộ dữ liệu không có trong danh mục.");

    public static Plan Compile(StudioDataset ds, StudioQueryRequest r)
    {
        var dims = new List<StudioColumn>();
        foreach (var (key, i) in (r.Dimensions ?? []).Select((k, i) => (k, i)))
        {
            var c = ds.Find(key);
            if (c is null || !c.Dimension) throw ValidationException.For($"dimensions[{i}]", $"Cột '{key}' không phải chiều được phép của bộ dữ liệu.");
            if (dims.Contains(c)) throw ValidationException.For($"dimensions[{i}]", $"Chiều '{c.Key}' bị lặp.");
            dims.Add(c);
        }
        if (dims.Count > MaxDimensions) throw ValidationException.For("dimensions", $"Tối đa {MaxDimensions} chiều.");

        var measures = new List<(StudioColumn Column, string Agg, string Key)>();
        foreach (var (m, i) in (r.Measures ?? []).Select((m, i) => (m, i)))
        {
            var c = ds.Find(m?.Column);
            if (c is null || c.Aggregations.Length == 0)
                throw ValidationException.For($"measures[{i}].column", $"Cột '{m?.Column}' không phải chỉ số được phép của bộ dữ liệu.");
            var agg = (m!.Agg ?? "").Trim().ToLowerInvariant();
            if (!Aggs.Contains(agg) || !c.Aggregations.Contains(agg))
                throw ValidationException.For($"measures[{i}].agg", $"Phép tính cho '{c.Key}': {string.Join(", ", c.Aggregations)}.");
            var key = $"{agg}_{c.Key}";
            if (measures.Any(x => x.Key == key)) throw ValidationException.For($"measures[{i}]", $"Chỉ số '{key}' bị lặp.");
            measures.Add((c, agg, key));
        }
        if (measures.Count > MaxMeasures) throw ValidationException.For("measures", $"Tối đa {MaxMeasures} chỉ số.");
        if (dims.Count == 0 && measures.Count == 0) throw ValidationException.For("dimensions", "Chọn ít nhất một chiều hoặc một chỉ số.");

        var limit = r.Limit ?? DefaultLimit;
        if (limit is < 1 or > MaxLimit) throw ValidationException.For("limit", $"Số dòng 1 – {MaxLimit}.");

        var p = new Dictionary<string, object?>();
        var where = new StringBuilder();
        var filters = new List<StudioFilter>();
        if ((r.Filters?.Count ?? 0) > MaxFilters) throw ValidationException.For("filters", $"Tối đa {MaxFilters} điều kiện lọc.");
        foreach (var (f, i) in (r.Filters ?? []).Select((f, i) => (f, i)))
        {
            var field = $"filters[{i}]";
            var c = ds.Find(f?.Column) ?? throw ValidationException.For($"{field}.column", $"Cột '{f?.Column}' không có trong bộ dữ liệu.");
            var op = (f!.Op ?? "").Trim().ToLowerInvariant();
            if (!StudioType.FilterOps(c.Type).Contains(op))
                throw ValidationException.For($"{field}.op", $"Phép lọc cho '{c.Key}': {string.Join(", ", StudioType.FilterOps(c.Type))}.");
            if (f.Value is not { } value) throw ValidationException.For($"{field}.value", "Thiếu giá trị lọc.");
            var name = $"f{i}";
            switch (op)
            {
                case "eq": p[name] = Parse(c, value, field); where.Append($" AND {c.Sql} = @{name}"); break;
                case "gte": p[name] = Parse(c, value, field); where.Append($" AND {c.Sql} >= @{name}"); break;
                case "lte": p[name] = Parse(c, value, field); where.Append($" AND {c.Sql} <= @{name}"); break;
                case "contains":
                    var text = (string)Parse(c, value, field)!;
                    p[name] = "%" + EscapeLike(text) + "%";
                    where.Append($" AND {c.Sql} LIKE @{name} ESCAPE '\\'");
                    break;
                case "between":
                    if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 2)
                        throw ValidationException.For($"{field}.value", "Khoảng lọc là mảng 2 giá trị [từ, đến].");
                    p[name + "a"] = Parse(c, value[0], field);
                    p[name + "b"] = Parse(c, value[1], field);
                    where.Append($" AND {c.Sql} BETWEEN @{name}a AND @{name}b");
                    break;
                case "in":
                    if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() is 0 or > MaxInValues)
                        throw ValidationException.For($"{field}.value", $"Danh sách 1 – {MaxInValues} giá trị.");
                    var parts = new List<string>();
                    var k = 0;
                    foreach (var item in value.EnumerateArray())
                    {
                        p[$"{name}_{k}"] = Parse(c, item, field);
                        parts.Add($"@{name}_{k++}");
                    }
                    where.Append($" AND {c.Sql} IN ({string.Join(", ", parts)})");
                    break;
            }
            filters.Add(new StudioFilter(c.Key, op, value.Clone()));
        }

        var columns = new List<StudioResultColumnDto>();
        var select = new List<string>();
        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (d, i) in dims.Select((d, i) => (d, i)))
        {
            select.Add($"{d.Sql} AS [d{i}]");
            aliases[d.Key] = $"[d{i}]";
            columns.Add(new StudioResultColumnDto(d.Key, d.Label, d.Type, "DIMENSION"));
        }
        foreach (var (m, i) in measures.Select((m, i) => (m, i)))
        {
            var (expr, label, type) = m.Agg switch
            {
                "count" => ($"COUNT({m.Column.Sql})", m.Column.Key == "Id" ? m.Column.Label : $"Số lượng – {m.Column.Label}", StudioType.Number),
                "sum" => ($"CAST(SUM({m.Column.Sql}) AS decimal(19,4))", $"Tổng – {m.Column.Label}", m.Column.Type),
                _ => ($"CAST(AVG(CAST({m.Column.Sql} AS decimal(19,4))) AS decimal(19,4))", $"Trung bình – {m.Column.Label}", m.Column.Type),
            };
            select.Add($"{expr} AS [m{i}]");
            aliases[m.Key] = $"[m{i}]";
            columns.Add(new StudioResultColumnDto(m.Key, label, type, "MEASURE"));
        }

        var sorts = new List<StudioSort>();
        if ((r.Sort?.Count ?? 0) > MaxSorts) throw ValidationException.For("sort", $"Tối đa {MaxSorts} cột sắp xếp.");
        var order = new List<string>();
        foreach (var (s, i) in (r.Sort ?? []).Select((s, i) => (s, i)))
        {
            var key = s?.Key?.Trim() ?? "";
            if (!aliases.TryGetValue(key, out var alias))
                throw ValidationException.For($"sort[{i}].key", $"Chỉ sắp xếp theo chiều / chỉ số đã chọn ('{key}' không có).");
            var dir = (s!.Dir ?? "asc").Trim().ToLowerInvariant();
            if (dir is not ("asc" or "desc")) throw ValidationException.For($"sort[{i}].dir", "asc hoặc desc.");
            var canonical = columns.First(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase)).Key;
            if (sorts.Any(x => x.Key == canonical)) throw ValidationException.For($"sort[{i}].key", "Cột sắp xếp bị lặp.");
            sorts.Add(new StudioSort(canonical, dir));
            order.Add($"{alias} {dir.ToUpperInvariant()}");
        }
        // A stable order: the chosen sort, then the dimensions in their order.
        foreach (var (d, i) in dims.Select((d, i) => (d, i)))
            if (!sorts.Any(s => s.Key == d.Key)) order.Add($"[d{i}] ASC");

        var definition = new StudioDefinition(dims.Select(d => d.Key).ToList(), measures.Select(m => new StudioMeasure(m.Column.Key, m.Agg)).ToList(),
            filters, sorts, limit);
        var groupBy = dims.Count > 0 ? "GROUP BY " + string.Join(", ", dims.Select(d => d.Sql)) : "";
        var orderBy = order.Count > 0 ? "ORDER BY " + string.Join(", ", order) : "";
        return new Plan(ds, definition, columns, string.Join(", ", select), where.ToString(), groupBy, orderBy, p);
    }

    /// <summary>The whole statement; the caller's scope arrives as @scopeAll / @scopeIds (dashboard rule: ProjectId in the permission's projects).</summary>
    public static string Sql(Plan plan) => $"""
        SELECT TOP (@top) {plan.Select}
        FROM rpt.{plan.Dataset.View} v
        WHERE (@scopeAll = 1 OR v.ProjectId IN @scopeIds){plan.Where}
        {plan.GroupBy}
        {plan.OrderBy};
        """;

    private static object? Parse(StudioColumn c, JsonElement v, string field)
    {
        var f = $"{field}.value";
        switch (c.Type)
        {
            case StudioType.Text:
                if (v.ValueKind != JsonValueKind.String) throw ValidationException.For(f, $"'{c.Key}' cần giá trị chữ.");
                var s = v.GetString()!.Trim();
                if (s.Length is 0 or > 200) throw ValidationException.For(f, "Giá trị 1 – 200 ký tự.");
                if (c.Values is { } allowed && !allowed.Contains(s, StringComparer.Ordinal))
                    throw ValidationException.For(f, $"'{s}' không phải giá trị của '{c.Key}'.");
                return s;
            case StudioType.Id:
                if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var id)) return id;
                if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out id)) return id;
                throw ValidationException.For(f, $"'{c.Key}' cần mã số.");
            case StudioType.Bool:
                return v.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => throw ValidationException.For(f, $"'{c.Key}' cần true / false."),
                };
            case StudioType.Date:
                if (v.ValueKind == JsonValueKind.String &&
                    DateOnly.TryParseExact(v.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
                throw ValidationException.For(f, $"'{c.Key}' cần ngày dạng yyyy-MM-dd.");
            case StudioType.Month:
                if (v.ValueKind == JsonValueKind.String && MonthPattern().IsMatch(v.GetString()!)) return v.GetString();
                throw ValidationException.For(f, $"'{c.Key}' cần tháng dạng yyyy-MM.");
            default:   // MONEY, NUMBER
                if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var n)) return n;
                if (v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out n)) return n;
                throw ValidationException.For(f, $"'{c.Key}' cần số.");
        }
    }

    internal static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");

    [GeneratedRegex("^[0-9]{4}-(0[1-9]|1[0-2])$")]
    private static partial Regex MonthPattern();
}
