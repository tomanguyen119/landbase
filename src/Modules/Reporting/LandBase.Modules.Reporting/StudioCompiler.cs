using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Reporting;

public sealed record StudioMeasure(string? Column, string? Agg);
public sealed record StudioFilter(string? Column, string? Op, JsonElement? Value);
public sealed record StudioSort(string? Key, string? Dir);
/// <summary>
/// A calculated measure (ADR-078): an arithmetic expression over the keys of the selected measures and numeric constants (+ − × ÷, parentheses),
/// parsed on the server – never SQL. Division by zero gives no value (NULL). <see cref="Format"/>: NUMBER, MONEY or PERCENT (× 100).
/// </summary>
public sealed record StudioCalculated(string? Label, string? Expression, string? Format = null);
/// <summary>Top-N (ADR-078): the N rows with the highest (or lowest, dir = asc) value of one measure.</summary>
public sealed record StudioTopN(string? Key, int? N, string? Dir = null);
/// <summary>Pivot (ADR-078): one of the chosen dimensions spreads across columns; the others stay as rows; totals per row, per column and overall.</summary>
public sealed record StudioPivot(string? Column);

/// <summary>A studio query (ADR-073, ADR-078): dataset code plus whitelisted column keys only. Limit 1–5000 (default 1000).</summary>
public sealed record StudioQueryRequest(string? Dataset, IReadOnlyList<string>? Dimensions, IReadOnlyList<StudioMeasure>? Measures,
    IReadOnlyList<StudioFilter>? Filters, IReadOnlyList<StudioSort>? Sort, int? Limit, IReadOnlyList<StudioCalculated>? Calculated = null,
    StudioTopN? Top = null, StudioPivot? Pivot = null);

/// <summary>The definition as stored with a saved report: the validated, normalised request without the dataset.</summary>
public sealed record StudioDefinition(IReadOnlyList<string> Dimensions, IReadOnlyList<StudioMeasure> Measures, IReadOnlyList<StudioFilter> Filters,
    IReadOnlyList<StudioSort> Sort, int Limit, IReadOnlyList<StudioCalculated>? Calculated = null, StudioTopN? Top = null, StudioPivot? Pivot = null);

public sealed record StudioResultColumnDto(string Key, string Label, string Type, string Kind);

/// <summary>
/// Turns a request into parameterised SQL over one dataset's view (pure; unit-tested). Every identifier in the SQL comes from the catalogue;
/// every value is a parameter. Anything outside the whitelist is a 400 (VALIDATION_ERROR) naming the field.
/// </summary>
internal static partial class StudioCompiler
{
    public const int MaxLimit = 5000, DefaultLimit = 1000, MaxDimensions = 6, MaxMeasures = 10, MaxFilters = 20, MaxSorts = 3, MaxInValues = 200,
        MaxCalculated = 5, MaxExpressionLength = 200, MaxTopN = 1000, MaxPivotColumns = 50;
    private static readonly string[] Formats = [StudioType.Number, StudioType.Money, StudioType.Percent];

    internal sealed record Dimension(StudioColumn Column, string Key, string Sql, string Type, string Label, string? Bucket);
    internal sealed record PivotPlan(int ColumnIndex);

    internal sealed record Plan(StudioDataset Dataset, StudioDefinition Definition, IReadOnlyList<StudioResultColumnDto> Columns, string Select,
        string Where, string GroupBy, string OrderBy, Dictionary<string, object?> Parameters, PivotPlan? Pivot = null, bool IsTopN = false)
    {
        public int DimensionCount => Definition.Dimensions.Count;
        /// <summary>Constant LEFT JOINs of the custom-field columns used anywhere in the query (ADR-084), in a stable order.</summary>
        public string Joins { get; init; } = "";
        /// <summary>A project custom field is used: the statement expects @cfpAll / @cfpIds (prj.project.view scope).</summary>
        public bool UsesProjectFields { get; init; }
        /// <summary>The catalogue column behind each dimension (same order as the dimensions), for labels.</summary>
        public IReadOnlyList<StudioColumn> DimensionColumns { get; init; } = [];
    }

    public static StudioDataset Dataset(string? code) =>
        StudioCatalogue.Find(code) ?? throw ValidationException.For("dataset", "Bộ dữ liệu không có trong danh mục.");

    public static Plan Compile(StudioDataset ds, StudioQueryRequest r)
    {
        // ------------------------------------------------------------------ dimensions ("Column" or "DateColumn:bucket")
        var dims = new List<Dimension>();
        foreach (var (raw, i) in (r.Dimensions ?? []).Select((k, i) => (k, i)))
        {
            var parts = (raw ?? "").Split(':', 2);
            var c = ds.Find(parts[0]);
            if (c is null || !c.Dimension) throw ValidationException.For($"dimensions[{i}]", $"Cột '{raw}' không phải chiều được phép của bộ dữ liệu.");
            Dimension d;
            if (parts.Length == 2)
            {
                var bucket = parts[1].Trim().ToLowerInvariant();
                if (!c.Bucketable || !StudioBucket.All.Contains(bucket))
                    throw ValidationException.For($"dimensions[{i}]",
                        $"Nhóm theo thời gian chỉ dùng cho cột ngày: {string.Join(", ", StudioBucket.All)}.");
                var (sql, type, label) = StudioBucket.Apply(bucket, c.Sql, c.Label);
                d = new Dimension(c, $"{c.Key}:{bucket}", sql, type, label, bucket);
            }
            else d = new Dimension(c, c.Key, c.Sql, c.Type, c.Label, null);
            if (dims.Any(x => x.Key == d.Key)) throw ValidationException.For($"dimensions[{i}]", $"Chiều '{d.Key}' bị lặp.");
            dims.Add(d);
        }
        if (dims.Count > MaxDimensions) throw ValidationException.For("dimensions", $"Tối đa {MaxDimensions} chiều.");

        // ------------------------------------------------------------------ measures
        var measures = new List<(StudioColumn Column, string Agg, string Key, string Expr, string Label, string Type)>();
        foreach (var (m, i) in (r.Measures ?? []).Select((m, i) => (m, i)))
        {
            var c = ds.Find(m?.Column);
            if (c is null || c.Aggregations.Length == 0)
                throw ValidationException.For($"measures[{i}].column", $"Cột '{m?.Column}' không phải chỉ số được phép của bộ dữ liệu.");
            var agg = (m!.Agg ?? "").Trim().ToLowerInvariant();
            if (!StudioAgg.All.Contains(agg) || !c.Aggregations.Contains(agg))
                throw ValidationException.For($"measures[{i}].agg", $"Phép tính cho '{c.Key}': {string.Join(", ", c.Aggregations)}.");
            var key = $"{agg}_{c.Key}";
            if (measures.Any(x => x.Key == key)) throw ValidationException.For($"measures[{i}]", $"Chỉ số '{key}' bị lặp.");
            var (expr, label, type) = agg switch
            {
                StudioAgg.Count => ($"COUNT({c.Sql})", c.Key == "Id" ? c.Label : $"Số lượng – {c.Label}", StudioType.Number),
                StudioAgg.CountDistinct => ($"COUNT(DISTINCT {c.Sql})", $"Số {c.Label.ToLowerInvariant()} khác nhau", StudioType.Number),
                StudioAgg.Sum => ($"CAST(SUM({c.Sql}) AS decimal(19,4))", $"Tổng – {c.Label}", c.Type),
                StudioAgg.Avg => ($"CAST(AVG(CAST({c.Sql} AS decimal(19,4))) AS decimal(19,4))", $"Trung bình – {c.Label}", c.Type),
                StudioAgg.Min => (c.Type == StudioType.Date ? $"MIN({c.Sql})" : $"CAST(MIN({c.Sql}) AS decimal(19,4))", $"Nhỏ nhất – {c.Label}", c.Type),
                _ => (c.Type == StudioType.Date ? $"MAX({c.Sql})" : $"CAST(MAX({c.Sql}) AS decimal(19,4))", $"Lớn nhất – {c.Label}", c.Type),
            };
            measures.Add((c, agg, key, expr, label, type));
        }
        if (measures.Count > MaxMeasures) throw ValidationException.For("measures", $"Tối đa {MaxMeasures} chỉ số.");

        var p = new Dictionary<string, object?>();

        // ------------------------------------------------------------------ calculated measures (server-side grammar, ADR-078)
        var calcs = new List<(StudioCalculated Def, string Key, string Expr, string Type)>();
        if ((r.Calculated?.Count ?? 0) > MaxCalculated) throw ValidationException.For("calculated", $"Tối đa {MaxCalculated} chỉ số tính toán.");
        foreach (var (cm, i) in (r.Calculated ?? []).Select((x, i) => (x, i)))
        {
            var field = $"calculated[{i}]";
            var label = (cm?.Label ?? "").Trim();
            if (label.Length is 0 or > 100) throw ValidationException.For($"{field}.label", "Tên chỉ số tính toán 1 – 100 ký tự.");
            var format = string.IsNullOrWhiteSpace(cm!.Format) ? StudioType.Number : cm.Format.Trim().ToUpperInvariant();
            if (!Formats.Contains(format)) throw ValidationException.For($"{field}.format", $"Một trong: {string.Join(", ", Formats)}.");
            var operands = measures.ToDictionary(m => m.Key, m => m.Expr, StringComparer.OrdinalIgnoreCase);
            var node = CalcParser.Parse(cm.Expression, $"{field}.expression", operands.Keys.ToList());
            var sql = node.ToSql(operands, p, $"k{i}_");
            if (format == StudioType.Percent) sql = $"100 * ({sql})";
            calcs.Add((new StudioCalculated(label, node.ToText(), format), $"calc_{i + 1}", $"CAST(ROUND({sql}, 4) AS decimal(38,4))", format));
        }
        if (dims.Count == 0 && measures.Count == 0) throw ValidationException.For("dimensions", "Chọn ít nhất một chiều hoặc một chỉ số.");

        var limit = r.Limit ?? DefaultLimit;
        if (limit is < 1 or > MaxLimit) throw ValidationException.For("limit", $"Số dòng 1 – {MaxLimit}.");

        // ------------------------------------------------------------------ filters
        var where = new StringBuilder();
        var filters = new List<StudioFilter>();
        var filterColumns = new List<StudioColumn>();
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
            filterColumns.Add(c);
        }

        // ------------------------------------------------------------------ select list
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
            select.Add($"{m.Expr} AS [m{i}]");
            aliases[m.Key] = $"[m{i}]";
            columns.Add(new StudioResultColumnDto(m.Key, m.Label, m.Type, "MEASURE"));
        }
        foreach (var (c, i) in calcs.Select((c, i) => (c, i)))
        {
            select.Add($"{c.Expr} AS [c{i}]");
            aliases[c.Key] = $"[c{i}]";
            columns.Add(new StudioResultColumnDto(c.Key, c.Def.Label!, c.Type, "MEASURE"));
        }
        var measureKeys = measures.Select(m => m.Key).Concat(calcs.Select(c => c.Key)).ToList();

        // ------------------------------------------------------------------ top-N
        StudioTopN? top = null;
        if (r.Top is { } t)
        {
            var key = t.Key?.Trim() ?? "";
            var canonical = measureKeys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                ?? throw ValidationException.For("top.key", $"Top-N theo một chỉ số đã chọn ('{key}' không có).");
            if (t.N is not { } n || n < 1 || n > MaxTopN) throw ValidationException.For("top.n", $"N từ 1 đến {MaxTopN}.");
            var dir = (t.Dir ?? "desc").Trim().ToLowerInvariant();
            if (dir is not ("asc" or "desc")) throw ValidationException.For("top.dir", "asc hoặc desc.");
            if (dims.Count == 0) throw ValidationException.For("top", "Top-N cần ít nhất một chiều.");
            top = new StudioTopN(canonical, n, dir);
        }

        // ------------------------------------------------------------------ pivot
        PivotPlan? pivot = null;
        StudioPivot? pivotDef = null;
        if (r.Pivot is { } pv)
        {
            var key = pv.Column?.Trim() ?? "";
            var idx = dims.FindIndex(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) throw ValidationException.For("pivot.column", $"Cột xoay phải là một chiều đã chọn ('{key}' không có).");
            if (measureKeys.Count == 0) throw ValidationException.For("pivot", "Bảng xoay cần ít nhất một chỉ số.");
            if (top is not null) throw ValidationException.For("pivot", "Không dùng Top-N cùng bảng xoay.");
            pivot = new PivotPlan(idx);
            pivotDef = new StudioPivot(dims[idx].Key);
        }

        // ------------------------------------------------------------------ sort
        var sorts = new List<StudioSort>();
        if ((r.Sort?.Count ?? 0) > MaxSorts) throw ValidationException.For("sort", $"Tối đa {MaxSorts} cột sắp xếp.");
        var order = new List<string>();
        if (pivot is not null)
        {
            // Totals first (so a cut never drops them): grand total, column totals, row totals, then the cells.
            order.Add("[gr] DESC");
            order.Add("[gc] DESC");
        }
        if (top is not null) order.Add($"{aliases[top.Key!]} {top.Dir!.ToUpperInvariant()}");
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

        string groupBy;
        if (pivot is not null)
        {
            var colSql = dims[pivot.ColumnIndex].Sql;
            var rowSql = dims.Where((_, i) => i != pivot.ColumnIndex).Select(d => d.Sql).ToList();
            var sets = rowSql.Count > 0
                ? $"({string.Join(", ", rowSql)}, {colSql}), ({string.Join(", ", rowSql)}), ({colSql}), ()"
                : $"({colSql}), ()";
            groupBy = $"GROUP BY GROUPING SETS ({sets})";
            select.Add(rowSql.Count > 0 ? $"GROUPING({rowSql[0]}) AS [gr]" : "1 AS [gr]");
            select.Add($"GROUPING({colSql}) AS [gc]");
        }
        else groupBy = dims.Count > 0 ? "GROUP BY " + string.Join(", ", dims.Select(d => d.Sql)) : "";

        var definition = new StudioDefinition(dims.Select(d => d.Key).ToList(), measures.Select(m => new StudioMeasure(m.Column.Key, m.Agg)).ToList(),
            filters, sorts, limit, calcs.Count == 0 ? null : calcs.Select(c => c.Def).ToList(), top, pivotDef);
        var orderBy = order.Count > 0 ? "ORDER BY " + string.Join(", ", order) : "";
        var used = dims.Select(d => d.Column).Concat(measures.Select(m => m.Column)).Concat(filterColumns).Where(c => c.Join is not null)
            .DistinctBy(c => c.Key).OrderBy(c => c.Key, StringComparer.Ordinal).ToList();
        return new Plan(ds, definition, columns, string.Join(", ", select), where.ToString(), groupBy, orderBy, p, pivot, top is not null)
        {
            Joins = string.Concat(used.Select(c => "\n" + c.Join)),
            UsesProjectFields = used.Any(c => c.ProjectScoped),
            DimensionColumns = dims.Select(d => d.Column).ToList(),
        };
    }

    /// <summary>Rows to read: the limit (or N of a top-N) plus one to tell whether more exist.</summary>
    public static int RowsToRead(Plan plan) => plan.IsTopN ? plan.Definition.Top!.N!.Value : plan.Definition.Limit + 1;

    /// <summary>The whole statement; the caller's scope arrives as @scopeAll / @scopeIds (dashboard rule: ProjectId in the permission's projects).</summary>
    public static string Sql(Plan plan) => $"""
        SELECT TOP (@top) {plan.Select}
        FROM rpt.{plan.Dataset.View} v{plan.Joins}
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

/// <summary>
/// The grammar of calculated measures (ADR-078), parsed here and re-emitted from the tree – the client's text never reaches SQL:
/// <code>
/// expr   := term (('+' | '-') term)*
/// term   := factor (('*' | '/') factor)*
/// factor := number | measureKey | '(' expr ')' | '-' factor
/// </code>
/// Operands are the keys of measures selected in the same query (e.g. <c>sum_AmountPaid</c>) and decimal constants (sent as parameters).
/// '×', '÷' and '−' are accepted for '*', '/' and '-'. Division by zero yields NULL (<c>NULLIF(divisor, 0)</c>).
/// </summary>
internal static class CalcParser
{
    private const int MaxDepth = 8, MaxOperands = 10;

    internal abstract record Node
    {
        public abstract string ToSql(IReadOnlyDictionary<string, string> operands, Dictionary<string, object?> p, string prefix);
        public abstract string ToText();
    }

    private sealed record Num(decimal Value) : Node
    {
        public override string ToSql(IReadOnlyDictionary<string, string> operands, Dictionary<string, object?> p, string prefix)
        {
            var name = $"{prefix}{p.Keys.Count(k => k.StartsWith(prefix, StringComparison.Ordinal))}";
            p[name] = Value;
            return $"CAST(@{name} AS decimal(38,6))";
        }
        public override string ToText() => Value.ToString(CultureInfo.InvariantCulture);
    }

    private sealed record Ref(string Key) : Node
    {
        public override string ToSql(IReadOnlyDictionary<string, string> operands, Dictionary<string, object?> p, string prefix) =>
            $"CAST({operands[Key]} AS decimal(38,6))";
        public override string ToText() => Key;
    }

    private sealed record Neg(Node Inner) : Node
    {
        public override string ToSql(IReadOnlyDictionary<string, string> operands, Dictionary<string, object?> p, string prefix) =>
            $"(-{Inner.ToSql(operands, p, prefix)})";
        public override string ToText() => $"-{Inner.ToText()}";
    }

    private sealed record Bin(char Op, Node Left, Node Right) : Node
    {
        public override string ToSql(IReadOnlyDictionary<string, string> operands, Dictionary<string, object?> p, string prefix)
        {
            var l = Left.ToSql(operands, p, prefix);
            var r = Right.ToSql(operands, p, prefix);
            // Division in float keeps the precision of ratios (decimal division would cut to 6 decimals); the result is rounded to 4 decimals.
            return Op == '/' ? $"(CAST({l} AS float) / NULLIF(CAST({r} AS float), 0))" : $"({l} {Op} {r})";
        }
        public override string ToText() => $"({Left.ToText()} {Op} {Right.ToText()})";
    }

    public static Node Parse(string? text, string field, IReadOnlyList<string> keys)
    {
        var s = (text ?? "").Trim();
        if (s.Length is 0 or > StudioCompiler.MaxExpressionLength)
            throw ValidationException.For(field, $"Biểu thức 1 – {StudioCompiler.MaxExpressionLength} ký tự.");
        var tokens = Tokenize(s, field);
        var pos = 0;
        var operands = 0;
        Node Expr(int depth)
        {
            if (depth > MaxDepth) throw ValidationException.For(field, "Biểu thức lồng quá sâu.");
            var left = Term(depth);
            while (pos < tokens.Count && tokens[pos] is "+" or "-")
            {
                var op = tokens[pos++][0];
                left = new Bin(op, left, Term(depth));
            }
            return left;
        }
        Node Term(int depth)
        {
            var left = Factor(depth);
            while (pos < tokens.Count && tokens[pos] is "*" or "/")
            {
                var op = tokens[pos++][0];
                left = new Bin(op, left, Factor(depth));
            }
            return left;
        }
        Node Factor(int depth)
        {
            if (pos >= tokens.Count) throw ValidationException.For(field, "Biểu thức chưa hoàn chỉnh.");
            var tok = tokens[pos++];
            if (tok == "-") return new Neg(Factor(depth + 1));
            if (tok == "(")
            {
                var inner = Expr(depth + 1);
                if (pos >= tokens.Count || tokens[pos] != ")") throw ValidationException.For(field, "Thiếu dấu ')'.");
                pos++;
                return inner;
            }
            if (++operands > MaxOperands) throw ValidationException.For(field, $"Tối đa {MaxOperands} toán hạng.");
            if (char.IsDigit(tok[0]))
            {
                if (tok.Length > 20 || !decimal.TryParse(tok, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n))
                    throw ValidationException.For(field, $"Hằng số '{tok}' không hợp lệ.");
                return new Num(n);
            }
            if (char.IsLetter(tok[0]))
            {
                var key = keys.FirstOrDefault(k => string.Equals(k, tok, StringComparison.OrdinalIgnoreCase))
                    ?? throw ValidationException.For(field, $"'{tok}' không phải chỉ số đã chọn trong báo cáo.");
                return new Ref(key);
            }
            throw ValidationException.For(field, $"Không mong đợi '{tok}'.");
        }
        var node = Expr(0);
        if (pos != tokens.Count) throw ValidationException.For(field, $"Không mong đợi '{tokens[pos]}'.");
        return node;
    }

    private static List<string> Tokenize(string s, string field)
    {
        var tokens = new List<string>();
        var i = 0;
        while (i < s.Length)
        {
            var ch = s[i];
            if (ch is ' ' or '\t') { i++; continue; }
            if (ch is '+' or '-' or '*' or '/' or '(' or ')' or '×' or '÷' or '−')
            {
                tokens.Add(ch switch { '×' => "*", '÷' => "/", '−' => "-", _ => ch.ToString() });
                i++;
                continue;
            }
            var start = i;
            if (ch is >= '0' and <= '9')
            {
                while (i < s.Length && (s[i] is >= '0' and <= '9' or '.')) i++;
                tokens.Add(s[start..i]);
                continue;
            }
            if (ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z')
            {
                while (i < s.Length && (s[i] is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_')) i++;
                tokens.Add(s[start..i]);
                continue;
            }
            throw ValidationException.For(field, $"Ký tự '{ch}' không được phép trong biểu thức (chỉ chỉ số, số, + − × ÷ và ngoặc).");
        }
        return tokens;
    }
}
