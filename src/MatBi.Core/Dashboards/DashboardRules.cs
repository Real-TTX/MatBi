using System.Text.Json;
using System.Text.RegularExpressions;
using MatBi.Core.Enums;
using MatBi.Core.Model;

namespace MatBi.Core.Dashboards;

/// <summary>How large a kind of tile is and what it can take. The editor gets the same table.</summary>
public sealed record TileShape(TileKind Kind, int W, int H, int LeastW, int LeastH, int LeastMeasures = 0, int MostMeasures = 0, int LeastRows = 0, int MostRows = 0, int LeastSplit = 0, int MostSplit = 0)
{
    /// <summary>Whether it shows numbers.</summary>
    public bool Asks => MostMeasures > 0;

    public bool Drills => Kind is TileKind.Bar or TileKind.Line or TileKind.Combo or TileKind.Ring;

    public bool Compares => Kind is TileKind.Number or TileKind.Bar or TileKind.Line or TileKind.Table;

    public bool Limits => Kind is TileKind.Bar or TileKind.Combo or TileKind.Ring or TileKind.Scatter;

    public bool Sorts => Kind is TileKind.Bar or TileKind.Combo or TileKind.Ring or TileKind.Table or TileKind.Pivot;
}

/// <summary>Puts a document in order, whoever sends it: the editor, the AI or a stranger. What is stored has been through here.</summary>
public static partial class DashboardRules
{
    public const int Columns = 12;
    public const int MostRows = 200;
    public const int MostHeight = 24;
    public const int MostPages = 20;
    public const int MostTiles = 40;
    public const int MostFilters = 10;
    public const int MostTop = 50;

    /// <summary>The slices of a ring that can still be told apart.</summary>
    public const int MostSlices = 6;
    public const int LongestText = 5000;
    public const int LongestName = 100;

    /// <summary>The most a document may have in signs when it comes in.</summary>
    public const int Longest = 600_000;

    public static IReadOnlyList<TileShape> Shapes { get; } =
    [
        new(TileKind.Number, 3, 3, 2, 2, 1, 1),
        new(TileKind.Bar, 6, 7, 3, 4, 1, 6, 1, 1, 0, 1),
        new(TileKind.Line, 6, 7, 3, 4, 1, 6, 1, 1, 0, 1),
        new(TileKind.Combo, 6, 7, 3, 4, 1, 4, 1, 1),
        new(TileKind.Ring, 4, 7, 3, 4, 1, 1, 1, 1),
        new(TileKind.Table, 6, 7, 3, 4, 0, 10, 0, 4),
        new(TileKind.Pivot, 6, 7, 4, 4, 1, 5, 1, 3, 0, 1),
        new(TileKind.Heat, 6, 7, 4, 4, 1, 1, 1, 1, 1, 1),
        new(TileKind.Scatter, 6, 7, 3, 5, 2, 3, 1, 1, 0, 1),
        new(TileKind.Gauge, 3, 5, 2, 4, 1, 1),
        new(TileKind.Text, 4, 3, 1, 1),
        new(TileKind.Image, 3, 4, 1, 1),
    ];

    public static TileShape Shape(TileKind kind) => Shapes.FirstOrDefault(x => x.Kind == kind) ?? throw Broken();

    /// <exception cref="RuleException">It is not a document, or too much of one.</exception>
    public static DashboardDocument Read(string? json) => Normalise(Parse<DashboardDocument>(json));

    /// <summary>Reads something that came as text. Every mistake in it is the same sentence.</summary>
    public static T Parse<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > Longest)
        {
            throw Broken();
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, DashboardDocument.Json) ?? throw Broken();
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw Broken();
        }
    }

    public static DashboardDocument Normalise(DashboardDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var (pages, filters) = (Known(document.Pages), Known(document.Filters));
        if (pages.Count > MostPages || filters.Count > MostFilters || pages.Any(x => Known(x.Tiles).Count > MostTiles))
        {
            throw new RuleException("Dashboard.TooMuch", null, MostPages, MostTiles, MostFilters);
        }

        if (pages.Count == 0)
        {
            pages = [new DashboardPage { Id = "p1" }];
        }

        Once(pages.Select(x => x.Id));
        Once(filters.Select(x => x.Id));
        Once(pages.SelectMany(x => x.Tiles).Select(x => x.Id));
        return new DashboardDocument { Pages = [.. pages.Select(Page)], Filters = [.. filters.Select(Filter)] };
    }

    /// <summary>One tile alone, as the editor sends it for the preview.</summary>
    public static DashboardTile Normalise(DashboardTile tile) => Tile(tile ?? throw Broken());

    /// <summary>Moves every tile up as far as it goes; what would lie on another one goes below it. The editor does the same (grid.js).</summary>
    public static IReadOnlyList<DashboardTile> Pack(IEnumerable<DashboardTile> tiles)
    {
        var placed = new List<DashboardTile>();
        foreach (var tile in tiles.OrderBy(x => x.Y).ThenBy(x => x.X))
        {
            var y = tile.Y;
            while (y > 0 && !placed.Exists(x => Touch(x, tile with { Y = y - 1 })))
            {
                y--;
            }

            while (placed.Exists(x => Touch(x, tile with { Y = y })))
            {
                y++;
            }

            placed.Add(tile with { Y = y });
        }

        return [.. placed.OrderBy(x => x.Y).ThenBy(x => x.X)];
    }

    private static bool Touch(DashboardTile a, DashboardTile b) => a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;

    private static DashboardPage Page(DashboardPage page)
    {
        var tiles = Pack(page.Tiles.Select(Tile));
        if (tiles.Any(x => x.Y + x.H > MostRows))
        {
            throw new RuleException("Dashboard.TooHigh");
        }

        // the order for the phone names every tile once, and says nothing when it is the usual one
        var reading = tiles.Select(x => x.Id).ToList();
        var phone = Known(page.Phone).Where(reading.Contains).Distinct().ToList();
        phone.AddRange(reading.Except(phone));
        return new DashboardPage { Id = page.Id, Name = Text(page.Name, LongestName) ?? "", Tiles = tiles, Phone = phone.SequenceEqual(reading) ? [] : phone };
    }

    private static DashboardTile Tile(DashboardTile tile)
    {
        if (!Id().IsMatch(tile.Id ?? ""))
        {
            throw Broken();
        }

        var shape = Shape(tile.Kind);
        var w = Math.Clamp(tile.W == 0 ? shape.W : tile.W, shape.LeastW, Columns);
        var place = new DashboardTile
        {
            Id = tile.Id!, Kind = tile.Kind, Title = Text(tile.Title, LongestName), W = w, X = Math.Clamp(tile.X, 0, Columns - w), Y = Math.Clamp(tile.Y, 0, MostRows),
            H = Math.Clamp(tile.H == 0 ? shape.H : tile.H, shape.LeastH, MostHeight),
        };
        if (tile.Kind == TileKind.Text)
        {
            return place with { Text = Text(tile.Text, LongestText) };
        }

        if (tile.Kind == TileKind.Image)
        {
            return place with { Image = tile.Image is > 0 ? tile.Image : null, Alt = Text(tile.Alt, 200), Cover = tile.Cover };
        }

        var split = Dimensions(tile.Split, shape.MostSplit);
        var measures = Ids(tile.Measures, split.Count > 0 && tile.Kind is TileKind.Bar or TileKind.Line ? 1 : shape.MostMeasures);
        var lines = tile.Kind == TileKind.Combo ? Ids(Known(tile.Lines).Except(measures), 4) : [];
        var rows = Dimensions(tile.Rows, shape.MostRows);
        var drill = shape.Drills && rows.Count > 0 ? Dimensions(tile.Drill, 4).Where(x => x != rows[0]).ToList() : [];
        var sort = tile.Sort is { By: { } by } && shape.Sorts && (measures.Concat(lines).Any(x => by == "m" + Number(x)) || rows.Any(x => by == "c" + Number(x.Column))) ? tile.Sort : null;
        if (!Enum.IsDefined(tile.Compare) || !Enum.IsDefined(tile.Wanted) || tile.Period is { } period && !Enum.IsDefined(period.Kind))
        {
            throw Broken();
        }

        return place with
        {
            Measures = measures, Lines = lines, Rows = rows, Split = split, Drill = drill, Filters = Filters(tile.Filters), Period = tile.Period is { Column: > 0 } ? tile.Period : null,
            Compare = shape.Compares ? tile.Compare : Compare.None, Sort = sort, Top = shape.Limits ? Math.Clamp(tile.Top, 0, tile.Kind == TileKind.Ring ? MostSlices : MostTop) : 0, NoRest = shape.Limits && tile.NoRest,
            Stacked = tile.Stacked && tile.Kind is TileKind.Bar or TileKind.Line or TileKind.Combo, Lying = tile.Lying && tile.Kind == TileKind.Bar, Area = tile.Area && tile.Kind == TileKind.Line,
            Labels = tile.Labels && shape.Asks && tile.Kind is not (TileKind.Number or TileKind.Table or TileKind.Pivot or TileKind.Gauge), NoTotals = tile.NoTotals && tile.Kind is TileKind.Table or TileKind.Pivot,
            Trend = tile.Kind == TileKind.Number && tile.Trend is { Column: > 0 } trend && Enum.IsDefined(trend.Grain) && trend.Grain != TimeGranularity.None ? trend : null,
            Wanted = tile.Kind is TileKind.Number or TileKind.Gauge ? tile.Wanted : Wanted.None, Target = tile.Kind == TileKind.Gauge ? tile.Target : null,
            TargetMeasure = tile.Kind == TileKind.Gauge && tile.TargetMeasure is > 0 ? tile.TargetMeasure : null,
        };
    }

    private static DashboardFilter Filter(DashboardFilter filter)
    {
        if (!Id().IsMatch(filter.Id ?? "") || !Enum.IsDefined(filter.Kind) || filter.Column < 0)
        {
            throw Broken();
        }

        return new DashboardFilter { Id = filter.Id!, Kind = filter.Kind, Column = filter.Column, Label = Text(filter.Label, LongestName), Start = FilterValues.Read(filter.Kind, filter.Start) };
    }

    private static List<QueryDimension> Dimensions(IReadOnlyList<QueryDimension>? all, int most)
    {
        var found = Known(all).Where(x => x.Column > 0).Distinct().Take(most).ToList();
        return found.TrueForAll(x => Enum.IsDefined(x.Grain)) ? found : throw Broken();
    }

    private static List<QueryFilter> Filters(IReadOnlyList<QueryFilter>? all)
    {
        var found = Known(all).Where(x => x.Column > 0).Take(10).Select(x => x with { Values = [.. Known(x.Values).Take(FilterValues.MostValues)] }).ToList();
        found.RemoveAll(x => x.Values.Count == 0 && x.Kind is not (FilterKind.Empty or FilterKind.Filled)); // not finished yet
        return found.TrueForAll(x => Enum.IsDefined(x.Kind) && x.Values.All(y => y.Length <= 500)) ? found : throw Broken();
    }

    private static List<long> Ids(IEnumerable<long>? all, int most) => [.. (all ?? []).Where(x => x > 0).Distinct().Take(most)];

    /// <summary>Without what is null, which nobody but a stranger sends.</summary>
    private static IReadOnlyList<T> Known<T>(IReadOnlyList<T>? all) => all is null ? [] : all.Any(x => x is null) ? throw Broken() : all;

    private static void Once(IEnumerable<string> ids)
    {
        var all = ids.ToList();
        if (all.Exists(x => !Id().IsMatch(x ?? "")) || all.Distinct().Count() != all.Count)
        {
            throw Broken();
        }
    }

    private static string? Text(string? text, int most) => string.IsNullOrWhiteSpace(text) ? null : text.Trim() is var trimmed && trimmed.Length <= most ? trimmed : throw new RuleException("Rule.TooLong", null, most);

    private static string Number(long id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static RuleException Broken() => new("Dashboard.Broken");

    [GeneratedRegex("^[a-z][a-z0-9]{0,15}$")]
    private static partial Regex Id();
}
