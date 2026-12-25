using System.Globalization;
using MatBi.Core.Model;

namespace MatBi.Core.Dashboards;

/// <summary>Reads what stands in the address for a filter. Anything else than these forms is refused.</summary>
public static class FilterValues
{
    public const int MostValues = 200;
    private const string Dots = "..";

    /// <summary><c>Last30Days</c>, or two days with dots between them, each of which may be missing.</summary>
    public static (PeriodKind Kind, DateOnly? From, DateOnly? To) Period(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (Split(text) is { } ends)
        {
            return (PeriodKind.Between, Day(ends.From), Day(ends.To));
        }

        return text.Length > 0 && char.IsAsciiLetter(text[0]) && Enum.TryParse<PeriodKind>(text, out var kind) && Enum.IsDefined(kind) && kind != PeriodKind.Between ? (kind, null, null) : throw Refused();
    }

    /// <summary>Two numbers with a point and dots between them, each of which may be missing.</summary>
    public static (decimal? From, decimal? To) Range(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Split(text) is { } ends ? (Number(ends.From), Number(ends.To)) : throw Refused();
    }

    public static string Write(DateOnly? from, DateOnly? to) => $"{from?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}{Dots}{to?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

    public static string Write(decimal? from, decimal? to) => $"{from?.ToString(CultureInfo.InvariantCulture)}{Dots}{to?.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The values without those that say nothing. Throws when one does not fit to the kind.</summary>
    public static IReadOnlyList<string> Read(FilterControl kind, IReadOnlyList<string>? values)
    {
        var all = (values ?? []).Where(x => x is not null).Distinct().ToList();
        switch (kind)
        {
            case FilterControl.List:
                return all.Count <= MostValues && all.TrueForAll(x => x.Length <= 500) ? all : throw Refused();
            case FilterControl.Period:
                all.RemoveAll(x => x.Length == 0 || x == Dots);
                return all.Count == 0 ? [] : all.Count == 1 && Period(all[0]) is var period ? period.Kind == PeriodKind.Between ? [Write(period.From, period.To)] : all : throw Refused();
            case FilterControl.Range:
                all.RemoveAll(x => x.Length == 0 || x == Dots);
                return all.Count == 0 ? [] : all.Count == 1 && Range(all[0]) is var range ? [Write(range.From, range.To)] : throw Refused();
            default:
                throw Refused();
        }
    }

    private static (string From, string To)? Split(string text) => text.IndexOf(Dots, StringComparison.Ordinal) is >= 0 and var at ? (text[..at], text[(at + 2)..]) : null;

    private static DateOnly? Day(string text) => text.Length == 0 ? null : DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : throw Refused();

    private static decimal? Number(string text) => text.Length == 0 ? null
        : text.Length <= 40 && decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ? number : throw Refused();

    private static RuleException Refused() => new("Dashboard.Filter");
}
