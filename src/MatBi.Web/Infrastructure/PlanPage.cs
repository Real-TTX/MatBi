using System.Globalization;
using MatBi.Core.Data;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Infrastructure;

/// <summary>A page with the fields of a schedule (<c>_Plan</c>).</summary>
public abstract class PlanPage : WorkspacePage
{
    private static readonly string[] Zones =
        ["Europe/Berlin", "Europe/Vienna", "Europe/Zurich", "Europe/London", "Europe/Paris", "Europe/Madrid", "Europe/Athens", "UTC", "America/New_York", "America/Chicago", "America/Los_Angeles", "Asia/Dubai", "Asia/Kolkata", "Asia/Singapore", "Asia/Tokyo", "Australia/Sydney"];

    [BindProperty]
    public Schedule Schedule { get; set; }

    [BindProperty]
    public int? EveryMinutes { get; set; } = 60;

    [BindProperty]
    public string? TimeOfDay { get; set; } = "06:00";

    [BindProperty]
    public string? Weekdays { get; set; } = "0";

    [BindProperty]
    public int? MonthDay { get; set; } = 1;

    [BindProperty]
    public string? TimeZone { get; set; } = "Europe/Berlin";

    /// <summary>What there is to choose from here.</summary>
    public abstract IReadOnlyList<Schedule> Kinds { get; }

    public virtual IReadOnlyList<Choice> Schedules => [.. Kinds.Select(x => new Choice(x.ToString(), T("Schedule." + x)))];

    public IReadOnlyList<Choice> DayChoices { get; } = [.. Days.Select(x => new Choice(x.ToString(CultureInfo.InvariantCulture), DayName(x)))];

    public IReadOnlyList<Choice> MonthDayChoices { get; } = [.. Enumerable.Range(1, 31).Select(x => new Choice(x.ToString(CultureInfo.InvariantCulture), MonthDayName(x)))];

    public IReadOnlyList<Choice> ZoneChoices => [.. Zones.Append(TimeZone ?? Zones[0]).Distinct().Select(x => new Choice(x, x))];

    /// <summary>What the fields say.</summary>
    protected Plan ReadPlan() => new(
        Schedule, EveryMinutes, TimeOnly.TryParseExact(TimeOfDay, ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null,
        (Weekdays ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var day) && day < 7 ? 1 << day : 0).Aggregate(0, (a, b) => a | b),
        MonthDay, TimeZone ?? "");

    protected void Show(Plan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        (Schedule, TimeZone, EveryMinutes, MonthDay) = (plan.Kind, plan.TimeZone, plan.EveryMinutes ?? EveryMinutes, plan.MonthDay ?? MonthDay);
        TimeOfDay = plan.TimeOfDay is { } time ? Time(time) : TimeOfDay;
        Weekdays = plan.Weekdays == 0 ? Weekdays : string.Join(',', Days.Where(x => (plan.Weekdays & (1 << x)) != 0));
    }

    /// <summary>The plan in words: "Montag, Mittwoch um 06:00".</summary>
    public static string When(Plan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var time = plan.TimeOfDay is { } at ? Time(at) + (plan.TimeZone == "Europe/Berlin" ? "" : $" ({plan.TimeZone})") : "";
        return plan.Kind switch
        {
            Schedule.Minutes => T("Schedule.Minutes.At", plan.EveryMinutes),
            Schedule.Daily => T("Schedule.Daily.At", time),
            Schedule.Weekly => T("Schedule.Weekly.At", string.Join(", ", Days.Where(x => (plan.Weekdays & (1 << x)) != 0).Select(DayName)), time),
            Schedule.Monthly => plan.MonthDay == 31 ? T("Schedule.Monthly.Last.At", time) : T("Schedule.Monthly.At", plan.MonthDay, time),
            _ => T("Schedule.ByHand"),
        };
    }

    /// <summary>Monday is 0.</summary>
    private static IEnumerable<int> Days => Enumerable.Range(0, 7);

    private static string DayName(int day) => CultureInfo.CurrentUICulture.DateTimeFormat.GetDayName((DayOfWeek)((day + 1) % 7));

    private static string MonthDayName(int day) => day == 31 ? T("Schedule.LastDay") : day.ToString(CultureInfo.InvariantCulture);

    private static string Time(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
}
