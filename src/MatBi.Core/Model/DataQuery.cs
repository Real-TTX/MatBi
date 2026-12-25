using MatBi.Core.Data;
using MatBi.Core.Enums;

namespace MatBi.Core.Model;

/// <summary>
/// What somebody wants to know: measures by dimensions. Everything is named by the number it has in the model; the service for queries checks each of them.
/// </summary>
public sealed record DataQuery
{
    public IReadOnlyList<long> Measures { get; init; } = [];
    public IReadOnlyList<QueryDimension> Dimensions { get; init; } = [];
    public IReadOnlyList<QueryFilter> Filters { get; init; } = [];
    public QueryPeriod? Period { get; init; }
    public Compare Compare { get; init; }
    public QuerySort? Sort { get; init; }

    /// <summary>How many lines come back at most. 0 stands for the usual number.</summary>
    public int Limit { get; init; }

    /// <summary>Lines left out at the beginning, for the next page.</summary>
    public int Offset { get; init; }

    /// <summary>Also the numbers over all lines, calculated anew and not added up.</summary>
    public bool Total { get; init; }

    /// <summary>Dimensions of which only the largest values stand alone.</summary>
    public IReadOnlyList<QueryTop> Tops { get; init; } = [];
}

/// <summary>Only the first values of a dimension, by the measure the query is sorted by, else by its first one. A dimension with a grain has none.</summary>
/// <param name="Dimension">Counted from 0.</param>
/// <param name="Rest">Everything else comes as one more value, calculated from its rows and not added up.</param>
public sealed record QueryTop(int Dimension, int Count, bool Rest);

/// <param name="Grain">For dates: what is put together. The first dimension with one is the time axis, where nothing is skipped.</param>
public sealed record QueryDimension(long Column, TimeGranularity Grain = TimeGranularity.None);

public enum FilterKind
{
    /// <summary>One of the values. An empty text stands for "nothing entered".</summary>
    In = 1,
    NotIn = 2,
    AtLeast = 3,
    AtMost = 4,
    Contains = 5,
    Empty = 6,
    Filled = 7,
}

/// <param name="Values">Dates as 2026-12-31, numbers with a point, yes and no as true and false.</param>
public sealed record QueryFilter(long Column, FilterKind Kind, IReadOnlyList<string> Values);

public enum PeriodKind
{
    /// <summary>From and To, each of them may be missing.</summary>
    Between = 0,
    Today = 1,
    ThisWeek = 2,
    ThisMonth = 3,
    ThisQuarter = 4,
    ThisYear = 5,
    LastMonth = 6,
    LastQuarter = 7,
    LastYear = 8,
    Last7Days = 9,
    Last30Days = 10,
    Last12Months = 11,
    Last90Days = 12,
}

/// <param name="Column">A column with dates.</param>
public sealed record QueryPeriod(long Column, PeriodKind Kind, DateOnly? From = null, DateOnly? To = null);

public enum Compare
{
    None = 0,

    /// <summary>The same length right before the period; without a period the step before on the time axis.</summary>
    PreviousPeriod = 1,
    PreviousYear = 2,

    /// <summary>From the first of January to the end of each step.</summary>
    YearToDate = 3,
}

/// <param name="Column">Counted from 0: first the dimensions, then the measures, then what they are compared with.</param>
public sealed record QuerySort(int Column, bool Descending);

public sealed record ResultDimension(long Column, string Name, string Table, ColumnType Type, TimeGranularity Grain);

public sealed record ResultMeasure(long Id, string Name, NumberFormat Format, int Decimals, string? Currency);

/// <param name="Keys">string, long, decimal, bool, DateOnly, DateTime or null, one for each dimension.</param>
/// <param name="Values">decimal, DateOnly, DateTime or null, one for each measure. Null is "nothing there", not zero.</param>
/// <param name="Compared">The same from the other period, empty without a comparison.</param>
public sealed record ResultRow(IReadOnlyList<object?> Keys, IReadOnlyList<object?> Values, IReadOnlyList<object?> Compared)
{
    /// <summary>One bit for each dimension whose value here is "everything else" (<see cref="QueryTop.Rest"/>).</summary>
    public int Rest { get; init; }

    public bool IsRest(int dimension) => (Rest & 1 << dimension) != 0;
}

/// <param name="More">There are more lines than were asked for.</param>
/// <param name="From">The period that was calculated, as days.</param>
public sealed record QueryResult(IReadOnlyList<ResultDimension> Dimensions, IReadOnlyList<ResultMeasure> Measures, IReadOnlyList<ResultRow> Rows, ResultRow? Total, bool More, DateOnly? From, DateOnly? To);
