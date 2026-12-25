using System.Text.Json;
using System.Text.Json.Serialization;
using MatBi.Core.Enums;
using MatBi.Core.Model;

namespace MatBi.Core.Dashboards;

/// <summary>The content of a dashboard. <see cref="DashboardRules"/> puts every document in order before it is stored.</summary>
public sealed record DashboardDocument
{
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(null, false) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        MaxDepth = 16,
    };

    public IReadOnlyList<DashboardPage> Pages { get; init; } = [];

    /// <summary>What people can choose above the tiles. They hold for every page.</summary>
    public IReadOnlyList<DashboardFilter> Filters { get; init; } = [];

    [JsonIgnore]
    public IEnumerable<DashboardTile> Tiles => Pages.SelectMany(x => x.Tiles);

    /// <summary>The columns it needs, so that none of them is deleted.</summary>
    public IEnumerable<long> Columns() => Filters.Select(x => x.Column).Concat(Tiles.SelectMany(x => x.Columns()));

    public IEnumerable<long> Measures() => Tiles.SelectMany(x => x.AllMeasures());
}

public sealed record DashboardPage
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public IReadOnlyList<DashboardTile> Tiles { get; init; } = [];

    /// <summary>The order below each other on a phone, when it is not the one of reading.</summary>
    public IReadOnlyList<string> Phone { get; init; } = [];
}

public enum TileKind
{
    /// <summary>One number, with a comparison and a small line.</summary>
    Number = 1,
    Bar = 2,
    Line = 3,

    /// <summary>Bars and lines together.</summary>
    Combo = 4,
    Ring = 5,
    Table = 6,
    Pivot = 7,

    /// <summary>A heat map.</summary>
    Heat = 8,
    Scatter = 9,

    /// <summary>A gauge with a target.</summary>
    Gauge = 10,
    Text = 11,
    Image = 12,
}

public enum Wanted
{
    /// <summary>A change is neither good nor bad.</summary>
    None = 0,
    More = 1,
    Less = 2,
}

/// <summary>A tile in the grid of twelve columns. What a kind does not use is empty.</summary>
public sealed record DashboardTile
{
    public string Id { get; init; } = "";
    public TileKind Kind { get; init; }

    /// <summary>Null: a title made of what is shown.</summary>
    public string? Title { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public int W { get; init; }
    public int H { get; init; }

    public IReadOnlyList<long> Measures { get; init; } = [];

    /// <summary>Of a combination: the measures drawn as lines.</summary>
    public IReadOnlyList<long> Lines { get; init; } = [];

    /// <summary>What the numbers are grouped by: the axis, the slices, the lines of a table or a pivot.</summary>
    public IReadOnlyList<QueryDimension> Rows { get; init; } = [];

    /// <summary>The colours of a chart, the columns of a pivot or a heat map.</summary>
    [JsonPropertyName("cols")]
    public IReadOnlyList<QueryDimension> Split { get; init; } = [];

    /// <summary>What a click leads to below the first of <see cref="Rows"/>. Empty: a date goes from year to day by itself.</summary>
    public IReadOnlyList<QueryDimension> Drill { get; init; } = [];

    /// <summary>What always holds in this tile.</summary>
    public IReadOnlyList<QueryFilter> Filters { get; init; } = [];

    /// <summary>A period of its own. Then the one above the tiles does not count here.</summary>
    public QueryPeriod? Period { get; init; }
    public Compare Compare { get; init; }
    public TileSort? Sort { get; init; }

    /// <summary>Only the largest ones; 0 for all.</summary>
    public int Top { get; init; }

    /// <summary>Whether what <see cref="Top"/> leaves out does not stand there as "others".</summary>
    public bool NoRest { get; init; }

    public bool Stacked { get; init; }

    /// <summary>Bars from left to right.</summary>
    public bool Lying { get; init; }

    /// <summary>A line with its area filled.</summary>
    public bool Area { get; init; }

    /// <summary>The values stand at the bars, slices and points.</summary>
    public bool Labels { get; init; }

    /// <summary>A table or a pivot without the line of totals.</summary>
    public bool NoTotals { get; init; }

    /// <summary>The date the small line of a number runs along.</summary>
    public QueryDimension? Trend { get; init; }
    public Wanted Wanted { get; init; }
    public decimal? Target { get; init; }
    public long? TargetMeasure { get; init; }
    public string? Text { get; init; }
    public long? Image { get; init; }

    /// <summary>What the image shows, for those who cannot see it.</summary>
    public string? Alt { get; init; }

    /// <summary>The image fills the tile and may be cut off at its edges.</summary>
    public bool Cover { get; init; }

    public IEnumerable<long> Columns() => Rows.Concat(Split).Concat(Drill).Select(x => x.Column).Concat(Filters.Select(x => x.Column)).Concat(Period is { } period ? [period.Column] : []).Concat(Trend is { } trend ? [trend.Column] : []);

    public IEnumerable<long> AllMeasures() => Measures.Concat(Lines).Concat(TargetMeasure is { } target ? [target] : []);

    /// <summary>What stands on the axis, one after the other when somebody goes deeper.</summary>
    public IReadOnlyList<QueryDimension> Levels()
    {
        if (Rows is not [var first, ..] || Kind is not (TileKind.Bar or TileKind.Line or TileKind.Combo or TileKind.Ring))
        {
            return Rows;
        }

        if (Drill.Count > 0)
        {
            return [first, .. Drill];
        }

        TimeGranularity[] finer = first.Grain switch
        {
            TimeGranularity.Year => [TimeGranularity.Quarter, TimeGranularity.Month, TimeGranularity.Day],
            TimeGranularity.Quarter => [TimeGranularity.Month, TimeGranularity.Day],
            TimeGranularity.Month or TimeGranularity.Week => [TimeGranularity.Day],
            _ => [],
        };
        return [first, .. finer.Select(x => new QueryDimension(first.Column, x))];
    }

    /// <summary>What a click in this tile can choose: its own dimensions and nothing else.</summary>
    public IReadOnlyList<QueryDimension> Offers() => [.. Levels(), .. Split];
}

/// <param name="By">A measure (<c>m5</c>) or a column (<c>c12</c>) of the tile.</param>
public sealed record TileSort(string By, bool Descending);

public enum FilterControl
{
    Period = 1,
    List = 2,
    Range = 3,
}

public sealed record DashboardFilter
{
    public string Id { get; init; } = "";
    public FilterControl Kind { get; init; }
    public long Column { get; init; }

    /// <summary>Null: the name of the column.</summary>
    public string? Label { get; init; }

    /// <summary>What is chosen at the beginning, written as in the address: <c>Last30Days</c>, <c>2026-01-01..2026-03-31</c>, <c>10..20</c> or the values of a list.</summary>
    public IReadOnlyList<string> Start { get; init; } = [];
}
