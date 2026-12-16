namespace LandBase.SharedKernel;

/// <summary>
/// Time source. Timestamps are stored in UTC; business dates (due dates, contract dates, rule effective dates)
/// are calendar dates in Vietnam time (01-ARCHITECTURE §6).
/// </summary>
public interface IClock
{
    DateTime UtcNow { get; }
    DateOnly BusinessToday { get; }
    DateOnly ToBusinessDate(DateTime utc);
}

public sealed class SystemClock : IClock
{
    public static readonly TimeZoneInfo VietnamTimeZone = ResolveVietnamTimeZone();

    public DateTime UtcNow => DateTime.UtcNow;
    public DateOnly BusinessToday => ToBusinessDate(UtcNow);

    public DateOnly ToBusinessDate(DateTime utc)
    {
        if (utc.Kind == DateTimeKind.Local) utc = utc.ToUniversalTime();
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), VietnamTimeZone);
        return DateOnly.FromDateTime(local);
    }

    private static TimeZoneInfo ResolveVietnamTimeZone()
    {
        foreach (var id in new[] { "Asia/Ho_Chi_Minh", "SE Asia Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        // Vietnam has used UTC+7 without daylight saving since 1975.
        return TimeZoneInfo.CreateCustomTimeZone("ICT", TimeSpan.FromHours(7), "Indochina Time", "Indochina Time");
    }
}
