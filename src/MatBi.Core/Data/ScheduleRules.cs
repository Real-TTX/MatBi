namespace MatBi.Core.Data;

/// <summary>When something runs again: an import, a report, the look at an alarm. A time of day means the clock on the wall in this time zone, in summer and in winter.</summary>
/// <param name="Weekdays">Monday is bit 0.</param>
/// <param name="MonthDay">31 means the last day of every month.</param>
public sealed record Plan(Schedule Kind, int? EveryMinutes = null, TimeOnly? TimeOfDay = null, int Weekdays = 0, int? MonthDay = null, string TimeZone = "Europe/Berlin")
{
    public static readonly Plan ByHand = new(Schedule.ByHand);
}

public static class ScheduleRules
{
    /// <summary>The shortest distance between two runs.</summary>
    public const int LeastMinutes = 5;

    public const int MostMinutes = 7 * 24 * 60;

    /// <summary>All seven days.</summary>
    public const int EveryDay = 0b111_1111;

    /// <returns>The next time in UTC, always after now. Null when it only runs by hand.</returns>
    public static DateTime? Next(Plan plan, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Kind == Schedule.Minutes)
        {
            return utcNow.AddMinutes(Math.Clamp(plan.EveryMinutes ?? 60, LeastMinutes, MostMinutes));
        }

        if (plan.Kind is not (Schedule.Daily or Schedule.Weekly or Schedule.Monthly))
        {
            return null;
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(plan.TimeZone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone));
        for (var i = 0; i <= 62; i++)
        {
            var day = today.AddDays(i);
            if (Holds(plan, day) && LocalTime.Utc(day.ToDateTime(plan.TimeOfDay ?? TimeOnly.MinValue), zone) is var at && at > utcNow)
            {
                return at;
            }
        }

        return null;
    }

    /// <summary>The plan without what its kind does not need.</summary>
    /// <param name="kinds">What there is to choose from here.</param>
    /// <exception cref="RuleException">Something is missing. The field is called like the property.</exception>
    public static Plan Check(Plan plan, params ReadOnlySpan<Schedule> kinds)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!kinds.Contains(plan.Kind))
        {
            throw new RuleException("Rule.Choose", "Schedule");
        }

        var zone = string.IsNullOrWhiteSpace(plan.TimeZone) ? Plan.ByHand.TimeZone : plan.TimeZone;
        return new Plan(
            plan.Kind,
            plan.Kind != Schedule.Minutes ? null : plan.EveryMinutes is >= LeastMinutes and <= MostMinutes ? plan.EveryMinutes : throw new RuleException("Rule.Minutes", "EveryMinutes", LeastMinutes, MostMinutes),
            plan.Kind is Schedule.ByHand or Schedule.Minutes ? null : plan.TimeOfDay ?? throw new RuleException("Rule.TimeOfDay", "TimeOfDay"),
            plan.Kind != Schedule.Weekly ? 0 : (plan.Weekdays & EveryDay) is > 0 and var days ? days : throw new RuleException("Rule.Weekdays", "Weekdays"),
            plan.Kind != Schedule.Monthly ? null : plan.MonthDay is >= 1 and <= 31 ? plan.MonthDay : throw new RuleException("Rule.MonthDay", "MonthDay"),
            TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _) ? zone : throw new RuleException("Rule.Choose", "TimeZone"));
    }

    private static bool Holds(Plan plan, DateOnly day) => plan.Kind switch
    {
        Schedule.Weekly => (plan.Weekdays & (1 << (((int)day.DayOfWeek + 6) % 7))) != 0,
        Schedule.Monthly => day.Day == Math.Min(plan.MonthDay ?? 1, DateTime.DaysInMonth(day.Year, day.Month)),
        _ => true,
    };
}
