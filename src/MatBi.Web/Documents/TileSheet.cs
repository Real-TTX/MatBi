using MatBi.Core.Dashboards;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Dashboards;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Documents;

/// <param name="Measure">Null for a column with values and not with numbers of a measure.</param>
public sealed record SheetColumn(string Name, ResultMeasure? Measure = null, TimeGranularity Grain = TimeGranularity.None);

/// <summary>A value with a notation of its own, where a column holds different measures.</summary>
public sealed record SheetCell(object? Value, ResultMeasure Measure);

/// <summary>A tile as a table for a file: real numbers and dates, nothing entered is nothing.</summary>
/// <param name="Cut">There are more lines than these.</param>
public sealed record TileSheet(IReadOnlyList<SheetColumn> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows, IReadOnlyList<object?>? Total, bool Cut)
{
    private static readonly ResultMeasure Percent = new(0, "", NumberFormat.Percent, 1, null);

    public static TileSheet Of(TileView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return view.Tile.Kind switch
        {
            TileKind.Pivot => Pivot(view),
            TileKind.Heat => Matrix(view, true),
            TileKind.Gauge => Gauge(view),
            TileKind.Bar or TileKind.Line when view.Tile.Split.Count > 0 => Matrix(view, false),
            _ => Lines(view),
        };
    }

    private static TileSheet Gauge(TileView view) => new(
        [new(view.Measure.Name, view.Measure), new(T("Tile.Target"), view.Measure), new(T("Tile.Reached", "").Trim(), Percent)], [[view.Value, view.Data.Target, view.Reached]], null, false);

    private static TileSheet Lines(TileView view)
    {
        var (result, compare) = (view.Result, view.Data.Compare);
        var change = compare is Compare.PreviousPeriod or Compare.PreviousYear;
        var columns = result.Dimensions.Select(Dimension).ToList();
        foreach (var measure in result.Measures)
        {
            columns.Add(new SheetColumn(measure.Name, measure));
            columns.AddRange(compare == Compare.None ? [] : [new SheetColumn(T("Tile.Compared", measure.Name, T("Compare." + compare)), measure)]);
            columns.AddRange(change ? [new SheetColumn(T("Tile.Compared", measure.Name, T("Explore.Change")), Percent)] : []);
        }

        return new TileSheet(columns, [.. result.Rows.Select(Row)], result.Total is { } total && result.Dimensions.Count > 0 ? Sum(result.Dimensions.Count, Numbers(total)) : null, result.More);

        IReadOnlyList<object?> Row(ResultRow row) => [.. row.Keys.Select((_, i) => Key(row, i, result.Dimensions[i].Grain)), .. Numbers(row)];

        IEnumerable<object?> Numbers(ResultRow row)
        {
            for (var i = 0; i < row.Values.Count; i++)
            {
                yield return row.Values[i];
                if (compare != Compare.None)
                {
                    yield return row.Compared.ElementAtOrDefault(i);
                }

                if (change)
                {
                    yield return ResultView.Change(row.Values[i], row.Compared.ElementAtOrDefault(i));
                }
            }
        }
    }

    /// <summary>The first dimension down, the second across, as the tile shows it.</summary>
    private static TileSheet Matrix(TileView view, bool sorted)
    {
        var result = view.Result;
        var (down, across) = (result.Dimensions[0], result.Dimensions[1]);
        var columns = result.Rows.Select(x => view.Key(x, 1)).Distinct().ToList();
        if (sorted && across.Grain != TimeGranularity.None)
        {
            columns = [.. result.Rows.OrderBy(x => x.Keys[1] as DateOnly? ?? DateOnly.MaxValue).Select(x => view.Key(x, 1)).Distinct()];
        }

        var lines = result.Rows.GroupBy(x => view.Key(x, 0)).Select(line =>
        {
            var cells = line.GroupBy(x => view.Key(x, 1)).ToDictionary(x => x.Key, x => x.First().Values[0]);
            return (IReadOnlyList<object?>)[Key(line.First(), 0, down.Grain), .. columns.Select(x => cells.GetValueOrDefault(x))];
        });
        return new TileSheet([Dimension(down), .. columns.Select(x => new SheetColumn(x, result.Measures[0]))], [.. lines], null, result.More);
    }

    private static TileSheet Pivot(TileView view)
    {
        var pivot = view.Pivot;
        var many = pivot.Measures.Count > 1;
        var columns = pivot.Rows.Select(Dimension).ToList();
        foreach (var head in pivot.Column is { } across ? pivot.Columns.Select(x => Cells.Key(x, across.Grain)).Append(T("Explore.Total")) : [""])
        {
            columns.AddRange(pivot.Measures.Select(x => new SheetColumn(head.Length == 0 ? x.Name : many ? $"{head}, {x.Name}" : head, x)));
        }

        return new TileSheet(columns, [.. pivot.Lines.Select(Row)], pivot.Total is { } total ? Sum(pivot.Rows.Count, Numbers(total)) : null, pivot.More);

        // a subtotal says so in the columns below its own
        IReadOnlyList<object?> Row(PivotLine line) => [.. pivot.Rows.Select((x, i) => i < line.Keys.Count ? Value(line.Keys[i], x.Grain) : i == line.Keys.Count ? T("Explore.Total") : null), .. Numbers(line)];

        static IEnumerable<object?> Numbers(PivotLine line) => line.Cells.SelectMany(x => x).Concat(line.Whole);
    }

    private static IReadOnlyList<object?> Sum(int labels, IEnumerable<object?> numbers) => [T("Explore.Total"), .. Enumerable.Repeat<object?>(null, labels - 1), .. numbers];

    private static SheetColumn Dimension(ResultDimension dimension) => new(Cells.Heading(dimension), null, dimension.Grain);

    private static object? Key(ResultRow row, int at, TimeGranularity grain) => row.IsRest(at) ? T("Tile.Rest") : Value(row.Keys[at], grain);

    /// <summary>A quarter and a week have no date a table program could write that way.</summary>
    private static object? Value(object? key, TimeGranularity grain) => key is DateOnly && grain is TimeGranularity.Quarter or TimeGranularity.Week ? Cells.Key(key, grain) : key;

    private static string T(string key, params object?[] values) => PageTexts.Get(key, values);
}
