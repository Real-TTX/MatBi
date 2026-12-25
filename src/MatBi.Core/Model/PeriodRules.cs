using MatBi.Core.Enums;

namespace MatBi.Core.Model;

/// <summary>Which days a period means, and by how much a comparison looks back.</summary>
public static class PeriodRules
{
    /// <summary>The first and the last day. A running month or year goes to its last day.</summary>
    public static (DateOnly? From, DateOnly? To) Days(QueryPeriod period, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(period);
        var month = new DateOnly(today.Year, today.Month, 1);
        var quarter = new DateOnly(today.Year, (today.Month - 1) / 3 * 3 + 1, 1);
        var year = new DateOnly(today.Year, 1, 1);
        var week = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        return period.Kind switch
        {
            PeriodKind.Between => (period.From, period.To),
            PeriodKind.Today => (today, today),
            PeriodKind.ThisWeek => (week, week.AddDays(6)),
            PeriodKind.ThisMonth => (month, month.AddMonths(1).AddDays(-1)),
            PeriodKind.ThisQuarter => (quarter, quarter.AddMonths(3).AddDays(-1)),
            PeriodKind.ThisYear => (year, year.AddYears(1).AddDays(-1)),
            PeriodKind.LastMonth => (month.AddMonths(-1), month.AddDays(-1)),
            PeriodKind.LastQuarter => (quarter.AddMonths(-3), quarter.AddDays(-1)),
            PeriodKind.LastYear => (year.AddYears(-1), year.AddDays(-1)),
            PeriodKind.Last7Days => (today.AddDays(-6), today),
            PeriodKind.Last30Days => (today.AddDays(-29), today),
            PeriodKind.Last90Days => (today.AddDays(-89), today),
            PeriodKind.Last12Months => (month.AddMonths(-11), month.AddMonths(1).AddDays(-1)),
            _ => throw new RuleException("Rule.Choose", "Period"),
        };
    }

    /// <summary>
    /// How far the other period lies back. Whole months are compared with whole months, so that February stands beside January although it is shorter; everything else goes by days.
    /// Weeks look back 52 weeks for the year before, so that a Monday stays a Monday.
    /// </summary>
    /// <exception cref="RuleException">There is neither a period nor a time axis.</exception>
    public static Shift Back(Compare compare, DateOnly? from, DateOnly? to, TimeGranularity axis)
    {
        if (compare == Compare.PreviousYear)
        {
            return axis == TimeGranularity.Week ? new Shift(0, 364) : new Shift(12, 0);
        }

        if (from is { } first && to is { } last)
        {
            var end = last.AddDays(1);
            return first.Day == 1 && end.Day == 1 && end > first
                ? new Shift((end.Year - first.Year) * 12 + end.Month - first.Month, 0)
                : new Shift(0, Math.Max(1, end.DayNumber - first.DayNumber));
        }

        return axis switch
        {
            TimeGranularity.Day => new Shift(0, 1),
            TimeGranularity.Week => new Shift(0, 7),
            TimeGranularity.Month => new Shift(1, 0),
            TimeGranularity.Quarter => new Shift(3, 0),
            TimeGranularity.Year => new Shift(12, 0),
            _ => throw new RuleException("Query.NeedsPeriod"),
        };
    }

    /// <summary>The first day of the step a day belongs to.</summary>
    public static DateOnly Start(DateOnly day, TimeGranularity grain) => grain switch
    {
        TimeGranularity.Week => day.AddDays(-(((int)day.DayOfWeek + 6) % 7)),
        TimeGranularity.Month => new DateOnly(day.Year, day.Month, 1),
        TimeGranularity.Quarter => new DateOnly(day.Year, (day.Month - 1) / 3 * 3 + 1, 1),
        TimeGranularity.Year => new DateOnly(day.Year, 1, 1),
        _ => day,
    };

    public static DateOnly Next(DateOnly start, TimeGranularity grain) => grain switch
    {
        TimeGranularity.Week => start.AddDays(7),
        TimeGranularity.Month => start.AddMonths(1),
        TimeGranularity.Quarter => start.AddMonths(3),
        TimeGranularity.Year => start.AddYears(1),
        _ => start.AddDays(1),
    };
}

public readonly record struct Shift(int Months, int Days);
