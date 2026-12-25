using System.Globalization;
using MatBi.Core;
using MatBi.Core.Data;

namespace MatBi.Infrastructure.Tables;

/// <summary>The rows of a calendar table: one a day, with everything reports group by.</summary>
internal static class CalendarRows
{
    /// <summary>The columns. The keys are their source names and belong to the texts <c>Calendar.*</c>.</summary>
    public static IReadOnlyList<(string Key, ColumnType Type)> Parts { get; } =
    [
        ("Date", ColumnType.Date), ("Year", ColumnType.Whole), ("Quarter", ColumnType.Whole), ("Month", ColumnType.Whole), ("MonthName", ColumnType.Text), ("Day", ColumnType.Whole),
        ("Weekday", ColumnType.Whole), ("WeekdayName", ColumnType.Text), ("Week", ColumnType.Whole), ("WeekYear", ColumnType.Whole),
        ("Weekend", ColumnType.YesNo), ("Holiday", ColumnType.YesNo), ("HolidayName", ColumnType.Text), ("Workday", ColumnType.YesNo), ("BridgeDay", ColumnType.YesNo),
    ];

    /// <summary>What every further state has, as <c>Holiday:BY</c>.</summary>
    private static readonly (string Key, ColumnType Type)[] OfState = [("Holiday", ColumnType.YesNo), ("HolidayName", ColumnType.Text), ("Workday", ColumnType.YesNo), ("BridgeDay", ColumnType.YesNo)];

    /// <summary>The columns of a calendar, in the order of its rows.</summary>
    public static IReadOnlyList<(string Key, ColumnType Type)> Of(IReadOnlyList<string> others) => [.. Parts, .. others.SelectMany(x => OfState.Select(y => ($"{y.Key}:{x}", y.Type)))];

    /// <summary>What a column is called at first: "Feiertag", for a further state "Feiertag (BY)".</summary>
    public static string NameOf(string key, string language) => key.Split(':') is [var part, var state] ? $"{TextCatalog.Get(language, "Calendar." + part)} ({state})" : TextCatalog.Get(language, "Calendar." + key);

    /// <summary>Monday is weekday 1, weeks are counted after ISO 8601. A workday is Monday to Friday without holidays, a bridge day the one workday between a holiday and a weekend.</summary>
    public static IEnumerable<object?[]> Of(CalendarSettings settings)
    {
        var names = CultureInfo.GetCultureInfo(settings.Language == Languages.German ? "de-DE" : "en-GB").DateTimeFormat;
        for (var year = settings.FromYear; year <= settings.ToYear; year++)
        {
            var places = settings.Others().Select(x => Holidays.Of(year, x == "DE" ? "" : x)).Prepend(Holidays.Of(year, settings.State)).ToList();
            for (var day = new DateOnly(year, 1, 1); day.Year == year; day = day.AddDays(1))
            {
                var moment = day.ToDateTime(TimeOnly.MinValue);
                var weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
                object?[] row =
                [
                    day, (long)year, (long)((day.Month + 2) / 3), (long)day.Month, names.GetMonthName(day.Month), (long)day.Day,
                    day.DayOfWeek == DayOfWeek.Sunday ? 7L : (long)day.DayOfWeek, names.GetDayName(day.DayOfWeek), (long)ISOWeek.GetWeekOfYear(moment), (long)ISOWeek.GetYear(moment),
                    weekend,
                ];
                yield return [.. row, .. places.SelectMany(x => Free(day, weekend, x))];
            }
        }

        object?[] Free(DateOnly day, bool weekend, IReadOnlyDictionary<DateOnly, string> holidays)
        {
            var holiday = holidays.GetValueOrDefault(day);
            return
            [
                holiday is not null, holiday is null ? null : TextCatalog.Get(settings.Language, "Holiday." + holiday), !weekend && holiday is null,
                holiday is null && (day.DayOfWeek == DayOfWeek.Friday && holidays.ContainsKey(day.AddDays(-1)) || day.DayOfWeek == DayOfWeek.Monday && (holidays.ContainsKey(day.AddDays(1)) || day.Month == 12 && day.Day == 31)),
            ];
        }
    }
}
