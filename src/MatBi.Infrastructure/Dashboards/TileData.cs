using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Model;

namespace MatBi.Infrastructure.Dashboards;

public sealed record BoardColumn(string Name, string Table, ColumnType Type);

/// <summary>What the parts of a dashboard are called. What the person may not know of is not in here.</summary>
public sealed record BoardNames(IReadOnlyDictionary<long, BoardColumn> Columns, IReadOnlyDictionary<long, ResultMeasure> Measures);

/// <summary>What a tile is asked for.</summary>
/// <param name="Fields">The fields of the address, see <see cref="BoardState"/>. <c>s</c> and <c>n</c> are the order and the page of a table.</param>
public sealed record TileRequest(string? Tile, IReadOnlyList<KeyValuePair<string, IReadOnlyList<string>>> Fields)
{
    /// <summary>How many lines of a table come at once. More than usual means: for a file or for paper, from the first line on.</summary>
    public int Lines { get; init; } = TileService.LinesOnPage;
}

/// <summary>Everything a tile shows.</summary>
public sealed record TileData(DashboardTile Tile, QueryResult? Result)
{
    public BoardNames Names { get; init; } = new(new Dictionary<long, BoardColumn>(), new Dictionary<long, ResultMeasure>());

    /// <summary>What was really compared: without a period and a time axis there is nothing to compare with.</summary>
    public Compare Compare { get; init; }

    public PivotData? Pivot { get; init; }

    /// <summary>The small line of a key figure.</summary>
    public QueryResult? Trend { get; init; }

    public decimal? Target { get; init; }

    /// <summary>The filters that do not reach the rows of this tile.</summary>
    public IReadOnlyList<string> Unreached { get; init; } = [];

    /// <summary>The way down that led here.</summary>
    public IReadOnlyList<BoardPoint> Path { get; init; } = [];

    /// <summary>What was clicked in this tile.</summary>
    public IReadOnlyList<BoardPoint> Clicks { get; init; } = [];

    /// <summary>Whether there is a step below the one that is shown.</summary>
    public bool GoesDeeper { get; init; }

    /// <summary>The order of a table, as in the document.</summary>
    public TileSort? Sort { get; init; }
    public int Page { get; init; } = 1;
}

/// <param name="Columns">The values across the top. Empty without a column dimension.</param>
/// <param name="More">There are more lines or columns than are shown.</param>
public sealed record PivotData(IReadOnlyList<ResultDimension> Rows, ResultDimension? Column, IReadOnlyList<ResultMeasure> Measures, IReadOnlyList<object?> Columns, IReadOnlyList<PivotLine> Lines, PivotLine? Total, bool More);

/// <summary>A line of a pivot. One with lines below it is the subtotal, calculated from the rows and not added up.</summary>
/// <param name="Keys">As many as it is deep.</param>
/// <param name="Cells">For each column the values of the measures.</param>
/// <param name="Whole">The values over all columns.</param>
public sealed record PivotLine(IReadOnlyList<object?> Keys, IReadOnlyList<IReadOnlyList<object?>> Cells, IReadOnlyList<object?> Whole);
