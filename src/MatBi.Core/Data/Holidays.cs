namespace MatBi.Core.Data;

/// <summary>The public holidays of the German states since 1995, with the years in which the laws changed. The keys belong to the texts <c>Holiday.*</c>.</summary>
public static class Holidays
{
    public const int FirstYear = 1995;
    public const int LastYear = 2100;

    /// <summary>The parts of Bavaria with mostly Catholic people, where Assumption Day is free too.</summary>
    public const string CatholicBavaria = "BYK";

    /// <summary>The states by their short names. Empty stands for the days that are free everywhere.</summary>
    public static IReadOnlyList<string> States { get; } = ["", "BW", "BY", CatholicBavaria, "BE", "BB", "HB", "HH", "HE", "MV", "NI", "NW", "RP", "SL", "SN", "ST", "SH", "TH"];

    /// <summary>The holidays of a year. When two fall on one day, the first one counts.</summary>
    public static IReadOnlyDictionary<DateOnly, string> Of(int year, string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var days = new Dictionary<DateOnly, string>();
        var easter = Easter(year);
        if (state == CatholicBavaria)
        {
            Add(new DateOnly(year, 8, 15), "Assumption");
            state = "BY";
        }

        Add(new DateOnly(year, 1, 1), "NewYear");
        Add(easter.AddDays(-2), "GoodFriday");
        Add(easter.AddDays(1), "EasterMonday");
        Add(new DateOnly(year, 5, 1), "Labour");
        Add(easter.AddDays(39), "Ascension");
        Add(easter.AddDays(50), "WhitMonday");
        Add(new DateOnly(year, 10, 3), "Unity");
        Add(new DateOnly(year, 12, 25), "Christmas");
        Add(new DateOnly(year, 12, 26), "SecondChristmas");
        In(new DateOnly(year, 1, 6), "Epiphany", "BW", "BY", "ST");
        In(easter, "Easter", "BB");
        In(easter.AddDays(49), "Whitsun", "BB");
        In(easter.AddDays(60), "CorpusChristi", "BW", "BY", "HE", "NW", "RP", "SL");
        In(new DateOnly(year, 8, 15), "Assumption", "SL");
        In(new DateOnly(year, 11, 1), "AllSaints", "BW", "BY", "NW", "RP", "SL");
        In(Repentance(year), "Repentance", "SN");
        In(new DateOnly(year, 10, 31), "Reformation", "BB", "MV", "SN", "ST", "TH");
        if (year >= 2018)
        {
            In(new DateOnly(year, 10, 31), "Reformation", "HB", "HH", "NI", "SH");
        }

        if (year == 2017)
        {
            Add(new DateOnly(year, 10, 31), "Reformation"); // 500 years, once everywhere
        }

        if (year >= 2019)
        {
            In(new DateOnly(year, 3, 8), "Women", "BE");
            In(new DateOnly(year, 9, 20), "Children", "TH");
        }

        if (year >= 2023)
        {
            In(new DateOnly(year, 3, 8), "Women", "MV");
        }

        if (year is 2020 or 2025)
        {
            In(new DateOnly(year, 5, 8), "Liberation", "BE");
        }

        return days;

        void Add(DateOnly day, string key) => days.TryAdd(day, key);

        void In(DateOnly day, string key, params ReadOnlySpan<string> states)
        {
            if (states.Contains(state))
            {
                Add(day, key);
            }
        }
    }

    /// <summary>Easter Sunday, reckoned after Butcher.</summary>
    public static DateOnly Easter(int year)
    {
        var (a, b, c) = (year % 19, year / 100, year % 100);
        var h = ((19 * a) + b - (b / 4) - ((b - ((b + 8) / 25) + 1) / 3) + 15) % 30;
        var l = (32 + (2 * (b % 4)) + (2 * (c / 4)) - h - (c % 4)) % 7;
        var m = (a + (11 * h) + (22 * l)) / 451;
        var day = h + l - (7 * m) + 114;
        return new DateOnly(year, day / 31, (day % 31) + 1);
    }

    /// <summary>The Wednesday before 23 November.</summary>
    private static DateOnly Repentance(int year)
    {
        var day = new DateOnly(year, 11, 22);
        while (day.DayOfWeek != DayOfWeek.Wednesday)
        {
            day = day.AddDays(-1);
        }

        return day;
    }
}
