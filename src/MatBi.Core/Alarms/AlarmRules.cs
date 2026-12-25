using MatBi.Core.Data;
using MatBi.Core.Enums;

namespace MatBi.Core.Alarms;

public static class AlarmRules
{
    public static bool IsChange(AlarmRule rule) => rule is AlarmRule.RisesBy or AlarmRule.FallsBy;

    /// <summary>Whether the limit is crossed. Null when nobody can say: there is no number, or nothing to compare it with.</summary>
    /// <param name="format">A share is entered as people read it: 25 means a quarter.</param>
    public static bool? Judge(AlarmRule rule, decimal limit, NumberFormat format, decimal? value, decimal? before)
    {
        if (value is not { } now)
        {
            return null;
        }

        var line = format == NumberFormat.Percent ? limit / 100 : limit;
        return rule switch
        {
            AlarmRule.Above => now > line,
            AlarmRule.Below => now < line,
            _ => Change(now, before) is { } change ? (rule == AlarmRule.RisesBy ? change : -change) >= limit : null,
        };
    }

    /// <summary>By how many percent a number has changed. Null: there was nothing before.</summary>
    public static decimal? Change(decimal? now, decimal? before) => now is { } a && before is { } b && b != 0 ? (a - b) / Math.Abs(b) * 100 : null;

    /// <summary>When the quiet hours of this moment end. Null: it is not quiet.</summary>
    public static DateTime? QuietUntil(TimeOnly? from, TimeOnly? to, string timeZone, DateTime utcNow)
    {
        if (from is not { } start || to is not { } end || start == end)
        {
            return null;
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
        var local = TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone);
        var (time, day) = (TimeOnly.FromDateTime(local), DateOnly.FromDateTime(local));
        return !time.IsBetween(start, end) ? null : LocalTime.Utc((time < end ? day : day.AddDays(1)).ToDateTime(end), zone);
    }
}
