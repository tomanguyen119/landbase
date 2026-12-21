using System.Globalization;

namespace LandBase.Platform.Formulas.Engine;

/// <summary>
/// Office hours for <c>ISBUSINESSHOURS(thời_điểm[, "HH:mm", "HH:mm"])</c> (LD-060, company C: deposits outside office hours need approval).
/// The instant is converted to Vietnam time (IANA Asia/Ho_Chi_Minh; Windows "SE Asia Standard Time"; fixed UTC+07:00 if the host has neither –
/// Vietnam has no daylight saving time) and is inside office hours when it is Monday – Friday and start ≤ local time &lt; end
/// (default 08:00 – 17:30). Public holidays and Saturday shifts are not considered: a tenant that needs them writes the condition explicitly.
/// An instant without an offset ("2027-01-04T09:30:00") is read as Vietnam local time.
/// </summary>
public static class BusinessHours
{
    public static readonly TimeOnly DefaultStart = new(8, 0);
    public static readonly TimeOnly DefaultEnd = new(17, 30);

    public static readonly TimeZoneInfo VietnamZone = FindZone();

    private static TimeZoneInfo FindZone()
    {
        foreach (var id in new[] { "Asia/Ho_Chi_Minh", "SE Asia Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("UTC+07", TimeSpan.FromHours(7), "UTC+07", "UTC+07");
    }

    public static DateTimeOffset ToVietnam(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, VietnamZone);

    public static bool IsWithin(DateTimeOffset instant, TimeOnly start, TimeOnly end)
    {
        var local = ToVietnam(instant);
        if (local.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) return false;
        var t = TimeOnly.FromTimeSpan(local.TimeOfDay);
        return t >= start && t < end;
    }

    public static bool IsWithin(DateTimeOffset instant) => IsWithin(instant, DefaultStart, DefaultEnd);

    /// <summary>ISO-8601 instant; without offset = Vietnam local time.</summary>
    public static bool TryParseInstant(string? text, out DateTimeOffset instant)
    {
        instant = default;
        var s = (text ?? "").Trim();
        if (s.Length is < 10 or > 40) return false;
        var hasOffset = s.EndsWith('Z') || s.EndsWith('z') || System.Text.RegularExpressions.Regex.IsMatch(s, @"[+-]\d{2}:?\d{2}$");
        if (hasOffset)
            return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out instant);
        if (!DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)) return false;
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        instant = new DateTimeOffset(local, VietnamZone.GetUtcOffset(local));
        return true;
    }

    public static bool TryParseTime(string? text, out TimeOnly time) =>
        TimeOnly.TryParseExact((text ?? "").Trim(), ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    /// <summary>Canonical text of an instant given to conditions: Vietnam time with offset, e.g. 2027-01-04T09:30:00+07:00.</summary>
    public static string Format(DateTimeOffset instant) => ToVietnam(instant).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    /// <summary>DATETIME input (DateTimeOffset, DateTime – UTC unless Kind says local –, or ISO text) to its canonical text.</summary>
    public static bool TryNormalize(object? raw, out string? text)
    {
        text = null;
        switch (raw)
        {
            case null: return true;
            case DateTimeOffset o: text = Format(o); return true;
            case DateTime d:
                text = Format(d.Kind == DateTimeKind.Local ? new DateTimeOffset(d) : new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)));
                return true;
            case string s when TryParseInstant(s, out var i): text = Format(i); return true;
            default: return false;
        }
    }
}
