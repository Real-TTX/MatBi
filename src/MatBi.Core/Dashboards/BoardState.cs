using System.Globalization;
using MatBi.Core.Enums;
using MatBi.Core.Model;

namespace MatBi.Core.Dashboards;

/// <summary>A value of a dimension somebody has clicked or gone into. Dates stand for the whole step.</summary>
/// <param name="Index">Its place in <see cref="DashboardTile.Offers"/>.</param>
/// <param name="Key">Null: nothing entered.</param>
public sealed record BoardPoint(string Tile, int Index, QueryDimension Dimension, string? Key)
{
    /// <summary>From when to when, for a date with a grain.</summary>
    public (DateOnly From, DateOnly To)? Days => Dimension.Grain == TimeGranularity.None || Key is null ? null
        : DateOnly.ParseExact(Key, "yyyy-MM-dd", CultureInfo.InvariantCulture) is var day ? (day, PeriodRules.Next(day, Dimension.Grain).AddDays(-1)) : null;
}

/// <summary>
/// What somebody has chosen while looking at a dashboard, as it stands in the address. It is held against the document: a field the dashboard does not offer is refused, not ignored.
/// <c>f.f1=Nord&amp;f.f1=Süd</c> chooses values of a filter, <c>all=f1</c> takes back what it starts with, <c>x=t2:0:Nord</c> is a click on a tile, <c>d=t2:2026-01-01</c> goes one step deeper.
/// </summary>
public sealed record BoardState
{
    private const int MostClicks = 10;

    /// <summary>What each filter lets through. A filter without values is not in here.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Filters { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    public IReadOnlyList<BoardPoint> Clicks { get; init; } = [];

    /// <summary>The way down in each tile, from the top.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<BoardPoint>> Paths { get; init; } = new Dictionary<string, IReadOnlyList<BoardPoint>>();

    /// <param name="page">Clicks and ways down belong to tiles of this page.</param>
    /// <param name="fields">The fields of the address. Those of other things are left alone.</param>
    /// <exception cref="RuleException">Something is not offered here.</exception>
    public static BoardState Read(DashboardDocument document, DashboardPage page, IEnumerable<KeyValuePair<string, IReadOnlyList<string>>> fields)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(page);
        var all = fields.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        if (all.Keys.Any(x => x.StartsWith("f.", StringComparison.Ordinal) && !document.Filters.Any(y => y.Id == x[2..])))
        {
            throw Refused();
        }

        var open = all.GetValueOrDefault("all") ?? [];
        if (open.Any(x => !document.Filters.Any(y => y.Id == x)))
        {
            throw Refused();
        }

        var filters = new Dictionary<string, IReadOnlyList<string>>();
        foreach (var filter in document.Filters)
        {
            var values = all.TryGetValue("f." + filter.Id, out var chosen) ? FilterValues.Read(filter.Kind, chosen) : open.Contains(filter.Id) ? [] : filter.Start;
            if (values.Count > 0)
            {
                filters[filter.Id] = values;
            }
        }

        var clicks = (all.GetValueOrDefault("x") ?? []).Select(x => Click(page, x)).DistinctBy(x => (x.Tile, x.Index)).ToList();
        var paths = new Dictionary<string, IReadOnlyList<BoardPoint>>();
        foreach (var step in all.GetValueOrDefault("d") ?? [])
        {
            var at = step.IndexOf(':', StringComparison.Ordinal);
            var tile = page.Tiles.FirstOrDefault(x => at > 0 && x.Id == step[..at]) ?? throw Refused();
            var (levels, path) = (tile.Levels(), paths.GetValueOrDefault(tile.Id) ?? []);
            if (!DashboardRules.Shape(tile.Kind).Drills || path.Count >= levels.Count - 1)
            {
                throw Refused(); // there is nothing below
            }

            paths[tile.Id] = [.. path, Point(tile, path.Count, levels[path.Count], step[(at + 1)..])];
        }

        return clicks.Count <= MostClicks ? new BoardState { Filters = filters, Clicks = clicks, Paths = paths } : throw Refused();
    }

    /// <summary>The end of an address that opens a page with these fields. Empty when there is nothing to say.</summary>
    public static string Address(string? page, IEnumerable<KeyValuePair<string, IReadOnlyList<string>>> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var parts = (page is null ? [] : new[] { "p=" + Uri.EscapeDataString(page) }).Concat(fields.SelectMany(x => x.Value.Select(y => $"{x.Key}={Uri.EscapeDataString(y)}"))).ToList();
        return parts.Count == 0 ? "" : "?" + string.Join('&', parts);
    }

    /// <summary>A value of one of the dimensions of a tile: <c>0:Nord</c>.</summary>
    public static BoardPoint Point(DashboardTile tile, string text)
    {
        ArgumentNullException.ThrowIfNull(tile);
        ArgumentNullException.ThrowIfNull(text);
        var at = text.IndexOf(':', StringComparison.Ordinal);
        var offers = tile.Offers();
        return at > 0 && int.TryParse(text.AsSpan(0, at), NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < offers.Count ? Point(tile, index, offers[index], text[(at + 1)..]) : throw Refused();
    }

    /// <summary>What a click in one tile means for the others: the value and the way that led to it.</summary>
    public IEnumerable<BoardPoint> ReachingFrom(BoardPoint click)
    {
        ArgumentNullException.ThrowIfNull(click);
        return (Paths.GetValueOrDefault(click.Tile) ?? []).Where(x => x.Index != click.Index).Append(click);
    }

    private static BoardPoint Click(DashboardPage page, string text)
    {
        var at = text.IndexOf(':', StringComparison.Ordinal);
        var tile = page.Tiles.FirstOrDefault(x => at > 0 && x.Id == text[..at]) ?? throw Refused();
        return Point(tile, text[(at + 1)..]);
    }

    private static BoardPoint Point(DashboardTile tile, int index, QueryDimension dimension, string key)
    {
        if (key.Length == 0)
        {
            return new BoardPoint(tile.Id, index, dimension, null);
        }

        if (dimension.Grain == TimeGranularity.None)
        {
            return key.Length <= 500 ? new BoardPoint(tile.Id, index, dimension, key) : throw Refused();
        }

        return DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day.Year is > 1 and < 9999
            ? new BoardPoint(tile.Id, index, dimension, PeriodRules.Start(day, dimension.Grain).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) : throw Refused();
    }

    private static RuleException Refused() => new("Dashboard.Filter");
}
