namespace MatBi.Core.Data;

/// <summary>The clock on the wall, in summer and in winter.</summary>
public static class LocalTime
{
    /// <summary>Where a day begins when nobody says otherwise.</summary>
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    /// <summary>The moment a local time means. One that the clock skips in spring is taken an hour later, one that comes twice in autumn the first time.</summary>
    public static DateTime Utc(DateTime local, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(30);
        }

        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);
    }

    /// <summary>When a day begins here.</summary>
    public static DateTime StartOf(DateOnly day) => Utc(day.ToDateTime(TimeOnly.MinValue), Zone);
}
