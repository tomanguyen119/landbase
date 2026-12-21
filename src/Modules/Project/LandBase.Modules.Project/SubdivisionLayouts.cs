using System.Text.Json;
using System.Text.RegularExpressions;
using LandBase.Modules.Project.Contracts;
using LandBase.SharedKernel;

namespace LandBase.Modules.Project;

public sealed record SubdivisionLayoutWingInput(string? Code, string? Name, string? FromUnit, string? ToUnit, string? Note);
public sealed record SubdivisionLayoutInput(string? CorridorLabel, IReadOnlyList<SubdivisionLayoutWingInput>? Wings);
/// <summary>Body of PUT /prj/projects/{id}/subdivisions/{sid}/layout: <c>Layout</c> null clears the layout.</summary>
public sealed record SubdivisionLayoutRequest(SubdivisionLayoutInput? Layout, string? RowVersion);

/// <summary>V180: validation, normalisation and parsing of <see cref="SubdivisionLayout"/> (prj.Subdivision.LayoutJson).</summary>
public static partial class SubdivisionLayouts
{
    public const int MaxWings = 8;
    public const string DefaultCorridorLabel = "Hành lang";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [GeneratedRegex("^[A-Z0-9_]{1,10}$")]
    private static partial Regex CodePattern();

    /// <summary>Validates the input and returns the normalised layout (codes upper-case, text trimmed, wings sorted by their first unit).</summary>
    public static SubdivisionLayout Normalize(SubdivisionLayoutInput input)
    {
        var corridor = string.IsNullOrWhiteSpace(input.CorridorLabel) ? DefaultCorridorLabel : input.CorridorLabel.Trim();
        if (corridor.Length > 50) throw ValidationException.For("layout.corridorLabel", "Tên hành lang tối đa 50 ký tự.");
        var raw = input.Wings ?? [];
        if (raw.Count is 0 or > MaxWings) throw ValidationException.For("layout.wings", $"Từ 1 đến {MaxWings} dãy.");
        var wings = new List<SubdivisionLayoutWing>();
        for (var i = 0; i < raw.Count; i++)
        {
            var w = raw[i] ?? throw ValidationException.For($"layout.wings[{i}]", "Thiếu thông tin dãy.");
            var field = $"layout.wings[{i}]";
            var code = (w.Code ?? "").Trim().ToUpperInvariant();
            if (!CodePattern().IsMatch(code)) throw ValidationException.For($"{field}.code", "Mã dãy 1–10 ký tự A–Z, 0–9, _.");
            var name = (w.Name ?? "").Trim();
            if (name.Length is 0 or > 100) throw ValidationException.For($"{field}.name", "Tên dãy bắt buộc, tối đa 100 ký tự.");
            var from = (w.FromUnit ?? "").Trim();
            var to = (w.ToUnit ?? "").Trim();
            if (from.Length is 0 or > 20) throw ValidationException.For($"{field}.fromUnit", "Căn đầu dãy bắt buộc, tối đa 20 ký tự.");
            if (to.Length is 0 or > 20) throw ValidationException.For($"{field}.toUnit", "Căn cuối dãy bắt buộc, tối đa 20 ký tự.");
            if (CompareUnit(from, to) > 0) throw ValidationException.For($"{field}.toUnit", "Căn cuối dãy phải không nhỏ hơn căn đầu dãy.");
            var note = string.IsNullOrWhiteSpace(w.Note) ? null : w.Note.Trim();
            if (note is { Length: > 200 }) throw ValidationException.For($"{field}.note", "Ghi chú tối đa 200 ký tự.");
            if (wings.Any(x => x.Code == code)) throw ValidationException.For($"{field}.code", $"Mã dãy {code} bị trùng.");
            var overlap = wings.FirstOrDefault(x => CompareUnit(from, x.ToUnit) <= 0 && CompareUnit(x.FromUnit, to) <= 0);
            if (overlap is not null)
                throw ValidationException.For($"{field}.fromUnit", $"Khoảng căn {from}–{to} trùng với dãy {overlap.Name} ({overlap.FromUnit}–{overlap.ToUnit}).");
            wings.Add(new SubdivisionLayoutWing(code, name, from, to, note));
        }
        return new SubdivisionLayout(1, corridor, wings.OrderBy(w => w.FromUnit, UnitComparer.Instance).ToList());
    }

    public static string Serialize(SubdivisionLayout layout) => JsonSerializer.Serialize(layout, Json);

    /// <summary>Reads a stored layout; a value that is not a valid version-1 layout reads as none (the grid falls back to today's display).</summary>
    public static SubdivisionLayout? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var l = JsonSerializer.Deserialize<SubdivisionLayout>(json, Json);
            return l is { V: 1, Wings.Count: > 0 } ? l : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Unit numbers compare as numbers when both are digits only (so "9" &lt; "10"), else ordinally.</summary>
    public static int CompareUnit(string a, string b) =>
        a.Length > 0 && b.Length > 0 && a.All(char.IsAsciiDigit) && b.All(char.IsAsciiDigit) && a.Length <= 18 && b.Length <= 18
            ? long.Parse(a).CompareTo(long.Parse(b))
            : string.CompareOrdinal(a, b);

    private sealed class UnitComparer : IComparer<string>
    {
        public static readonly UnitComparer Instance = new();
        public int Compare(string? x, string? y) => CompareUnit(x ?? "", y ?? "");
    }
}
