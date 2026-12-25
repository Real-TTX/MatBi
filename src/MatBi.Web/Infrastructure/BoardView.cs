using System.Globalization;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Dashboards;

namespace MatBi.Web.Infrastructure;

/// <summary>What stands above the tiles: the filters with what is chosen in them, and what was clicked.</summary>
public sealed class BoardView(DashboardDocument document, DashboardPage page, BoardState state, BoardNames names, TilePlace place)
{
    /// <summary>Between the values of a list. A sign nobody has in the data.</summary>
    public const string Between = "␟";

    /// <summary>"Nothing entered" as a choice of a list.</summary>
    public const string Nothing = "␀";

    public DashboardDocument Document => document;

    public DashboardPage Page => page;

    public BoardNames Names => names;

    public TilePlace Place => place;

    public IReadOnlyList<BoardPoint> Clicks => state.Clicks;

    /// <summary>How many filters let less through than everything.</summary>
    public int Filtered => state.Filters.Count;

    public bool IsChanged { get; init; }

    public string Label(DashboardFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return filter.Label ?? (filter.Kind == FilterControl.Period ? T("Explore.Period") : names.Columns.GetValueOrDefault(filter.Column)?.Name ?? T("Board.Filter.Gone"));
    }

    public IReadOnlyList<string> Values(DashboardFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return state.Filters.GetValueOrDefault(filter.Id) ?? [];
    }

    /// <summary>The period of a filter for its two fields: which one, and the days when they are chosen by hand.</summary>
    public (string Kind, string Days) Period(DashboardFilter filter) => Values(filter) is [var one, ..] ? FilterValues.Period(one).Kind == PeriodKind.Between ? (nameof(PeriodKind.Between), one) : (one, "") : ("", "");

    public (string From, string To) Range(DashboardFilter filter)
    {
        var (from, to) = Values(filter) is [var one, ..] ? FilterValues.Range(one) : (null, null);
        return (Text(from), Text(to));

        static string Text(decimal? number) => number?.ToString(CultureInfo.InvariantCulture) ?? "";
    }

    /// <summary>The chosen values of a list, so that the closed field can name them.</summary>
    public IReadOnlyList<Choice> Chosen(DashboardFilter filter) => [.. Values(filter).Select(x => Value(x, names.Columns.GetValueOrDefault(filter.Column)?.Type ?? ColumnType.Text))];

    /// <summary>A value of a list as a choice, from the text it has in the address.</summary>
    public static Choice Value(string text, ColumnType type)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length == 0 ? new Choice(Nothing, T("Explore.NoValue"))
            : new Choice(text, type != ColumnType.Text && MatBi.Core.Data.Values.TryRead(text, type, Notation.English, TimeZoneInfo.Utc, out var value) ? Cells.Text(value) : text);
    }

    public static IReadOnlyList<Choice> Periods => [new("", T("Period.All")), .. BoardTexts.Periods.Select(x => new Choice(x.ToString(), T("Period." + x)))];

    /// <summary>What is chosen in a tile, for the reader above the tiles: "Region: Nord".</summary>
    public string Chip(BoardPoint point)
    {
        ArgumentNullException.ThrowIfNull(point);
        return T("Board.Chip", names.Columns.GetValueOrDefault(point.Dimension.Column)?.Name ?? "", BoardTexts.Point(point, names));
    }

    /// <summary>The tiles in the order of reading, with their place below each other on a phone.</summary>
    public IEnumerable<(DashboardTile Tile, string Class)> Tiles()
    {
        var phone = page.Phone.Count > 0 ? page.Phone : [.. page.Tiles.Select(x => x.Id)];
        var kinds = page.Tiles.ToDictionary(x => x.Id, x => x.Kind);
        for (var i = 0; i < page.Tiles.Count; i++)
        {
            var tile = page.Tiles[i];
            var at = phone.ToList().IndexOf(tile.Id);

            // two key figures stand side by side on a phone, a single one takes the whole width
            var first = at;
            while (first > 0 && kinds[phone[first - 1]] == TileKind.Number)
            {
                first--;
            }

            var half = tile.Kind == TileKind.Number && ((at - first) % 2 == 1 || at + 1 < phone.Count && kinds[phone[at + 1]] == TileKind.Number);
            yield return (tile, string.Create(CultureInfo.InvariantCulture, $"x{tile.X} w{tile.W} y{tile.Y} h{tile.H} p{at}{(half ? " is-half" : "")}{(tile is { Kind: TileKind.Number, Compare: Compare.None, Trend: null } ? " is-plain" : "")} is-{tile.Kind.ToString().ToLowerInvariant()}"));
        }
    }

    private static string T(string key, params object?[] values) => PageTexts.Get(key, values);
}
