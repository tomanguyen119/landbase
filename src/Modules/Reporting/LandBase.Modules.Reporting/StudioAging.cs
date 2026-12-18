using System.Globalization;
using System.Text.Json;
using LandBase.SharedKernel;

namespace LandBase.Modules.Reporting;

/// <summary>
/// Receivable aging buckets (ADR-096, BQ-171 point 1). Age always counts from the DUE date (grace days only matter for penalties – see IsInGrace /
/// IsPastGrace); the bucket thresholds are a tenant setting (RPT_AGING_BUCKETS, chief accountant to confirm) with the recommended default
/// 30 / 60 / 90 / 180 days. Codes: NOT_DUE, D0_{t1}, D{t1+1}_{t2}, …, D{tn+1}_PLUS, NO_DUE_DATE. The column SQL is built from validated integers
/// only (never from a request).
/// </summary>
internal static class StudioAging
{
    public static readonly int[] DefaultThresholds = [30, 60, 90, 180];
    public const int MaxThresholds = 8, MaxDays = 3650;

    public sealed record Setting(IReadOnlyList<int> Thresholds);

    public static IReadOnlyList<string> Codes(IReadOnlyList<int> t)
    {
        var codes = new List<string> { "NOT_DUE" };
        for (var i = 0; i < t.Count; i++) codes.Add($"D{(i == 0 ? 0 : t[i - 1] + 1)}_{t[i]}");
        codes.Add($"D{t[^1] + 1}_PLUS");
        codes.Add("NO_DUE_DATE");
        return codes;
    }

    public static StudioColumn Column(IReadOnlyList<int> t)
    {
        var codes = Codes(t);
        var cases = string.Join(" ", t.Select((d, i) => $"WHEN v.DaysPastDue <= {d.ToString(CultureInfo.InvariantCulture)} THEN '{codes[i + 1]}'"));
        var sql = $"CASE WHEN v.DueDate IS NULL THEN 'NO_DUE_DATE' WHEN v.DaysPastDue < 0 THEN 'NOT_DUE' {cases} ELSE '{codes[^2]}' END";
        return new StudioColumn("AgingBucket", "Nhóm tuổi nợ", StudioType.Text, sql, true, [], [.. codes]);
    }

    /// <summary>Strictly increasing whole days, 1..3650, 1..8 thresholds.</summary>
    public static IReadOnlyList<int> Validate(IReadOnlyList<int>? thresholds)
    {
        if (thresholds is null || thresholds.Count is 0 or > MaxThresholds)
            throw ValidationException.For("thresholds", $"Nhập 1 – {MaxThresholds} mốc số ngày.");
        for (var i = 0; i < thresholds.Count; i++)
        {
            if (thresholds[i] is < 1 or > MaxDays) throw ValidationException.For("thresholds", $"Mỗi mốc từ 1 đến {MaxDays} ngày.");
            if (i > 0 && thresholds[i] <= thresholds[i - 1]) throw ValidationException.For("thresholds", "Các mốc phải tăng dần.");
        }
        return thresholds.ToArray();
    }

    public static IReadOnlyList<int> Read(string? json)
    {
        if (json is null) return DefaultThresholds;
        try { return Validate(JsonSerializer.Deserialize<Setting>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))?.Thresholds); }
        catch (Exception e) when (e is JsonException or ValidationException) { return DefaultThresholds; }
    }
}
