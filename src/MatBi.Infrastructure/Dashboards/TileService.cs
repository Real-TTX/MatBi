using System.Globalization;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Model;

namespace MatBi.Infrastructure.Dashboards;

/// <summary>
/// The numbers of the tiles. The browser names a dashboard, a version, a tile and what was chosen; the query comes from the stored document and runs with the rights of the person who looks.
/// </summary>
public sealed class TileService(DashboardService dashboards, QueryService queries, MatBiDbContext db, QueryGate gate)
{
    /// <summary>More colours cannot be told apart. The others are put together.</summary>
    public const int MostColours = 6;
    private const int MostBars = 200;
    private const int MostPoints = 1000;
    private const int MostPivotColumns = 50;
    private const int MostPivotLines = 1000;
    public const int LinesOnPage = 50;

    /// <summary>What a tile shows, from the version the person may see.</summary>
    /// <exception cref="NotFoundException">The dashboard has no such tile.</exception>
    public async Task<TileData> TileAsync(Person person, long workspace, long id, string? version, TileRequest request, CancellationToken cancel = default) => await TileAsync(await dashboards.ContentAsync(person, workspace, id, version, cancel), request, cancel);

    /// <param name="content">Whoever hands it over has checked the access. The numbers are read with the rights it names.</param>
    public async Task<TileData> TileAsync(DashboardContent content, TileRequest request, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        return await AskAsync(content.Reading, content.Document, request, cancel);
    }

    /// <summary>What a tile would show, for the editor. The document is not stored.</summary>
    /// <param name="id">The dashboard it is for: whoever has nothing else can only ask for what is in it.</param>
    public async Task<TileData> PreviewAsync(Person person, long workspace, long id, DashboardDocument document, TileRequest request, CancellationToken cancel = default) =>
        await AskAsync(await dashboards.ReadingAsync(person, workspace, id, cancel), DashboardRules.Normalise(document), request, cancel);

    /// <summary>The rows behind a value of a tile.</summary>
    /// <param name="points">The value: <c>0:Nord</c> for each dimension, see <see cref="DashboardTile.Offers"/>.</param>
    /// <param name="measure">Its place among the measures of the tile.</param>
    public async Task<RowsBehind> RowsAsync(Person person, long workspace, long id, string? version, TileRequest request, IReadOnlyList<string> points, int measure, int page, CancellationToken cancel = default) =>
        await RowsAsync(await dashboards.ContentAsync(person, workspace, id, version, cancel), request, points, measure, page, cancel);

    public async Task<RowsBehind> RowsAsync(DashboardContent content, TileRequest request, IReadOnlyList<string> points, int measure, int page, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(points);
        var document = content.Document;
        var (tile, state) = Find(document, request);
        var chosen = points.Select(x => BoardState.Point(tile, x)).ToList();
        IReadOnlyList<long> measures = tile.Kind == TileKind.Combo ? [.. tile.Measures, .. tile.Lines] : tile.Measures;
        if (!content.Rows || !DashboardRules.Shape(tile.Kind).Asks || measure < 0 || measure >= Math.Max(1, measures.Count))
        {
            throw new RuleException("Dashboard.Filter");
        }

        using var leave = await gate.EnterAsync(content.Reading.Gate, cancel);
        return await queries.ReadAsync(content.Reading, async reader =>
        {
            Demand(reader.Model, tile);
            var asked = Prepare(reader, document, tile, state, chosen);
            var one = asked.Query with { Measures = measures.Count > 0 ? [measures[measure]] : [], Dimensions = tile.Rows };
            var table = new QueryBuilder(reader.Model, one, reader.Today).Facts()[0];
            var own = reader.Model.Tables[table].Columns.Where(x => !x.Missing && reader.Model.IsOpen(x)).OrderBy(x => x.Position).Select(x => x.Id).Take(60).ToList();
            var others = tile.Rows.Concat(tile.Split).Concat(tile.Drill).Select(x => x.Column).Distinct().Where(x => !own.Contains(x) && reader.Model.IsOpen(reader.Model.Columns[x]));
            return await reader.BehindAsync(asked.Query, table, [.. own, .. others], page, cancel);
        }, cancel: cancel);
    }

    /// <summary>The values somebody can choose in a filter with a list.</summary>
    public async Task<(IReadOnlyList<object?> Values, bool More)> ValuesAsync(Person person, long workspace, long id, string? version, string? filter, string? search, int page, CancellationToken cancel = default) =>
        await ValuesAsync(await dashboards.ContentAsync(person, workspace, id, version, cancel), filter, search, page, cancel);

    public async Task<(IReadOnlyList<object?> Values, bool More)> ValuesAsync(DashboardContent content, string? filter, string? search, int page, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        return await ValuesAsync(content.Reading, content.Document.Filters.FirstOrDefault(x => x.Id == filter && x.Kind == FilterControl.List)?.Column ?? throw new NotFoundException(), search, page, cancel);
    }

    /// <summary>The values of any column the person may use, for those who edit the dashboard.</summary>
    public async Task<(IReadOnlyList<object?> Values, bool More)> ValuesOfColumnAsync(Person person, long workspace, long id, long column, string? search, int page, CancellationToken cancel = default) =>
        await ValuesAsync(await dashboards.ReadingAsync(person, workspace, id, cancel), column, search, page, cancel);

    private async Task<(IReadOnlyList<object?> Values, bool More)> ValuesAsync(Reading reading, long column, string? search, int page, CancellationToken cancel)
    {
        const int most = 50;
        using var leave = await gate.EnterAsync(reading.Gate, cancel);
        return await queries.ReadAsync(reading, async reader =>
        {
            IReadOnlyList<QueryFilter> filters = [];
            search = search?.Trim();
            if (!string.IsNullOrEmpty(search) && reader.Model.Columns.TryGetValue(column, out var found))
            {
                if (found.Type != ColumnType.Text && QueryValues.Read([search], found.Type, true) is null)
                {
                    return ((IReadOnlyList<object?>)[], false); // not a value of this kind
                }

                filters = [new QueryFilter(column, found.Type == ColumnType.Text ? FilterKind.Contains : FilterKind.In, [search])];
            }

            var result = await reader.RunAsync(new DataQuery { Dimensions = [new QueryDimension(column)], Filters = filters, Limit = most, Offset = (Math.Clamp(page, 1, 1000) - 1) * most }, cancel);
            return ([.. result.Rows.Select(x => x.Keys[0])], result.More);
        }, cancel: cancel);
    }

    /// <summary>What the columns and measures of a dashboard are called, as far as whoever reads may know of them.</summary>
    public async Task<BoardNames> NamesAsync(Reading reading, DashboardDocument document, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Names(await ModelSnapshot.LoadAsync(db, reading, cancel), document);
    }

    public Task<BoardNames> NamesAsync(DashboardContent content, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        return NamesAsync(content.Reading, content.Document, cancel);
    }

    private static BoardNames Names(ModelSnapshot model, DashboardDocument document) => new(
            document.Columns().Distinct().Where(x => model.Columns.TryGetValue(x, out var column) && model.IsOpen(column)).ToDictionary(x => x, x => new BoardColumn(model.Columns[x].Name, model.NameOf(model.TableOf(model.Columns[x])), model.Columns[x].Type)),
            document.Measures().Distinct().Where(x => model.Measures.TryGetValue(x, out var measure) && model.IsOpen(measure)).Select(x => model.Measures[x]).ToDictionary(x => x.Id, x => new ResultMeasure(x.Id, x.Name, x.Format, x.Decimals, x.Currency)));

    /// <summary>The query of a tile with everything that was chosen.</summary>
    private sealed record Asked(DataQuery Query, IReadOnlyList<string> Unreached);

    private static (DashboardTile Tile, BoardState State) Find(DashboardDocument document, TileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var page = document.Pages.FirstOrDefault(x => x.Tiles.Any(y => y.Id == request.Tile)) ?? throw new NotFoundException();
        return (page.Tiles.First(x => x.Id == request.Tile), BoardState.Read(document, page, request.Fields));
    }

    private static void Demand(ModelSnapshot model, DashboardTile tile)
    {
        if (DashboardModel.Problem(model, tile) is { } problem)
        {
            throw new RuleException(problem, tile.Id);
        }
    }

    private async Task<TileData> AskAsync(Reading reading, DashboardDocument document, TileRequest request, CancellationToken cancel)
    {
        var (tile, state) = Find(document, request);
        if (!DashboardRules.Shape(tile.Kind).Asks)
        {
            return DashboardModel.Unfinished(tile) is { } problem ? throw new RuleException(problem, tile.Id) : new TileData(tile, null);
        }

        using var leave = await gate.EnterAsync(reading.Gate, cancel);
        return await queries.ReadAsync(reading, async reader =>
        {
            Demand(reader.Model, tile);
            var asked = Prepare(reader, document, tile, state, []);
            var data = tile.Kind switch
            {
                TileKind.Number => await NumberAsync(reader, tile, asked.Query, cancel),
                TileKind.Gauge => await GaugeAsync(reader, tile, asked.Query, cancel),
                TileKind.Table => await TableAsync(reader, tile, asked.Query, request, cancel),
                TileKind.Pivot => await PivotAsync(reader, tile, asked.Query, cancel),
                _ => await ChartAsync(reader, tile, asked.Query, state, cancel),
            };
            return data with { Names = Names(reader.Model, document), Unreached = asked.Unreached, Clicks = [.. state.Clicks.Where(x => x.Tile == tile.Id)], Path = state.Paths.GetValueOrDefault(tile.Id) ?? [] };
        }, cancel: cancel);
    }

    private static async Task<TileData> NumberAsync(QueryReader reader, DashboardTile tile, DataQuery query, CancellationToken cancel)
    {
        var compare = Comparable(reader, tile, query, []);
        var result = await reader.RunAsync(query with { Compare = compare }, cancel);
        var trend = tile.Trend is null ? null : await reader.RunAsync(query with { Dimensions = [tile.Trend] }, cancel);
        return new TileData(tile, result) { Compare = compare, Trend = trend };
    }

    private static async Task<TileData> GaugeAsync(QueryReader reader, DashboardTile tile, DataQuery query, CancellationToken cancel)
    {
        var result = await reader.RunAsync(query, cancel);
        var target = tile.TargetMeasure is { } measure ? (await reader.RunAsync(query with { Measures = [measure] }, cancel)).Rows[0].Values[0] as decimal? : tile.Target;
        return new TileData(tile, result) { Target = target };
    }

    private static async Task<TileData> TableAsync(QueryReader reader, DashboardTile tile, DataQuery query, TileRequest request, CancellationToken cancel)
    {
        string? One(string name) => request.Fields.FirstOrDefault(x => x.Key == name).Value is [var value, ..] ? value : null;
        var sort = One("s") is { Length: > 1 } by ? new TileSort(by.TrimStart('-'), by[0] == '-') : tile.Sort;
        var page = request.Lines == LinesOnPage && int.TryParse(One("n"), NumberStyles.None, CultureInfo.InvariantCulture, out var asked) ? Math.Clamp(asked, 1, 100_000) : 1;
        query = query with
        {
            Dimensions = tile.Rows, Sort = Sort(tile, tile.Rows, sort, true), Limit = request.Lines, Offset = (page - 1) * request.Lines, Total = !tile.NoTotals && tile.Measures.Count > 0, Compare = Comparable(reader, tile, query, tile.Rows),
        };
        return new TileData(tile, await reader.RunAsync(query, cancel)) { Compare = query.Compare, Sort = sort, Page = page };
    }

    private static async Task<TileData> ChartAsync(QueryReader reader, DashboardTile tile, DataQuery query, BoardState state, CancellationToken cancel)
    {
        var (levels, path) = (tile.Levels(), state.Paths.GetValueOrDefault(tile.Id) ?? []);
        IReadOnlyList<QueryDimension> dimensions = [levels[path.Count], .. tile.Split];
        var tops = new List<QueryTop>();
        if (dimensions[0].Grain == TimeGranularity.None && tile.Kind != TileKind.Line)
        {
            // a ring cannot show many slices, and bars are never so many that they become a wall
            var most = tile.Top > 0 ? tile.Top : tile.Kind == TileKind.Ring ? MostColours : tile.Kind is TileKind.Scatter or TileKind.Heat ? MostBars : MostBars / 4;
            tops.Add(new QueryTop(0, most, !tile.NoRest && tile.Kind is not (TileKind.Scatter or TileKind.Heat)));
        }

        if (tile.Split is [{ Grain: TimeGranularity.None }])
        {
            tops.Add(tile.Kind == TileKind.Heat ? new QueryTop(1, MostPivotColumns, false) : new QueryTop(1, MostColours, true));
        }

        query = query with { Dimensions = dimensions, Measures = tile.Kind == TileKind.Combo ? [.. tile.Measures, .. tile.Lines] : tile.Measures, Compare = Comparable(reader, tile, query, dimensions), Tops = tops, Total = tile.Kind == TileKind.Ring, Limit = MostPoints * (tile.Split.Count > 0 ? 8 : 1) };
        query = query with { Sort = Sort(tile, dimensions, tile.Sort, false) };
        var result = await reader.RunAsync(query, cancel);
        if (tile.Split is [{ Grain: not TimeGranularity.None }] && tile.Kind != TileKind.Heat && result.Rows.Select(x => x.Keys[1]).Distinct().Count() > MostColours)
        {
            throw new RuleException("Tile.TooManyColours", tile.Id, MostColours);
        }

        return new TileData(tile, result) { Compare = query.Compare, GoesDeeper = path.Count < levels.Count - 1 };
    }

    /// <summary>
    /// Asks for every depth of the lines on its own, with the columns and over all of them. So a subtotal of an average is the average of its rows and not the sum of other averages.
    /// </summary>
    private static async Task<TileData> PivotAsync(QueryReader reader, DashboardTile tile, DataQuery query, CancellationToken cancel)
    {
        var (rows, split) = (tile.Rows, tile.Split);
        var columns = new List<object?>();
        QueryResult? head = null;
        var more = false;
        if (split.Count > 0)
        {
            head = await reader.RunAsync(query with { Dimensions = split, Sort = new QuerySort(0, false), Limit = MostPivotColumns }, cancel);
            columns = [.. head.Rows.Where(x => split[0].Grain == TimeGranularity.None || x.Values.Any(y => y is not null)).Select(x => x.Keys[0])];
            more = head.More;
        }

        var places = columns.Select((x, i) => (QueryReader.Place(x), i)).ToDictionary(x => x.Item1, x => x.i);
        var (levels, first) = (new List<Dictionary<string, List<PivotLine>>>(), (QueryResult?)null);
        for (var depth = 1; depth <= rows.Count; depth++)
        {
            var dimensions = rows.Take(depth).ToList();
            var wholes = await reader.RunAsync(query with { Dimensions = dimensions, Sort = Sort(tile, dimensions, tile.Sort, true), Limit = MostPivotLines }, cancel);
            var cells = new Dictionary<string, IReadOnlyList<object?>[]>();
            if (split.Count > 0)
            {
                foreach (var row in (await reader.RunAsync(query with { Dimensions = [.. dimensions, .. split], Limit = QueryService.MostLines }, cancel)).Rows)
                {
                    var name = Name(row.Keys, depth);
                    if (places.TryGetValue(QueryReader.Place(row.Keys[depth]), out var at))
                    {
                        (cells.TryGetValue(name, out var line) ? line : cells[name] = Empty())[at] = row.Values;
                    }
                }
            }

            // the time axis fills its steps for every other value; lines nobody has rows for are left out
            var lines = wholes.Rows.Where(x => depth == 1 || x.Values.Any(y => y is not null)).Select(x => new PivotLine(x.Keys, cells.GetValueOrDefault(Name(x.Keys, depth)) ?? Empty(), x.Values));
            levels.Add(lines.GroupBy(x => Name(x.Keys, depth - 1)).ToDictionary(x => x.Key, x => x.ToList()));
            (first, more) = (wholes, more || wholes.More);
        }

        PivotLine? total = null;
        if (!tile.NoTotals)
        {
            var whole = (await reader.RunAsync(query, cancel)).Rows[0].Values;
            var cells = Empty();
            foreach (var row in head?.Rows ?? [])
            {
                if (places.TryGetValue(QueryReader.Place(row.Keys[0]), out var at))
                {
                    cells[at] = row.Values;
                }
            }

            total = new PivotLine([], cells, whole);
        }

        var all = new List<PivotLine>();
        Add(0, "");
        return new TileData(tile, null) { Pivot = new PivotData(first!.Dimensions, head?.Dimensions[0], first.Measures, columns, [.. all.Take(MostPivotLines)], total, more || all.Count > MostPivotLines), Sort = tile.Sort };

        IReadOnlyList<object?>[] Empty() => [.. columns.Select(_ => (IReadOnlyList<object?>)new object?[tile.Measures.Count])];

        static string Name(IReadOnlyList<object?> keys, int depth) => string.Concat(keys.Take(depth).Select(x => QueryReader.Place(x) + "\u0001"));

        void Add(int depth, string parent)
        {
            foreach (var line in depth < levels.Count ? levels[depth].GetValueOrDefault(parent) ?? [] : [])
            {
                all.Add(line);
                Add(depth + 1, Name(line.Keys, depth + 1));
            }
        }
    }

    /// <summary>A comparison needs a time axis or a period, and the time before a period is only known when it has both ends. Without that the numbers stand alone.</summary>
    private static Compare Comparable(QueryReader reader, DashboardTile tile, DataQuery query, IReadOnlyList<QueryDimension> dimensions) => dimensions.Any(x => x.Grain != TimeGranularity.None)
        || query.Period is { } period && (tile.Compare != Compare.PreviousPeriod || PeriodRules.Days(period, reader.Today) is ({ }, { })) ? tile.Compare : Compare.None;

    /// <summary>The order as the place of a column: dimensions first, then measures.</summary>
    /// <param name="strict">Whether an order by something the tile does not show is refused. In a chart the axis changes with the way down.</param>
    private static QuerySort? Sort(DashboardTile tile, IReadOnlyList<QueryDimension> dimensions, TileSort? sort, bool strict)
    {
        if (sort is null)
        {
            return null;
        }

        var (row, measure) = (-1, -1);
        if (sort.By.Length > 1 && long.TryParse(sort.By.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            (row, measure) = (sort.By[0] == 'c' ? dimensions.ToList().FindIndex(x => x.Column == id) : -1, sort.By[0] == 'm' ? tile.Measures.Concat(tile.Lines).ToList().IndexOf(id) : -1);
        }

        if (row < 0 && measure < 0 && strict && !(sort == tile.Sort))
        {
            throw new RuleException("Dashboard.Filter");
        }

        return row >= 0 ? new QuerySort(row, sort.Descending) : measure >= 0 ? new QuerySort(dimensions.Count + measure, sort.Descending) : null;
    }

    /// <summary>Puts together what the tile always says, the filters above the tiles, the clicks in the others and the way down in this one.</summary>
    /// <param name="more">Values that count as well.</param>
    private static Asked Prepare(QueryReader reader, DashboardDocument document, DashboardTile tile, BoardState state, IReadOnlyList<BoardPoint> more)
    {
        var model = reader.Model;
        var facts = new QueryBuilder(model, new DataQuery { Measures = [.. tile.AllMeasures().Distinct()], Dimensions = tile.Rows }, reader.Today).Facts();
        var (period, filters, unreached) = (tile.Period, tile.Filters.ToList(), new List<string>());
        foreach (var filter in document.Filters.Where(x => state.Filters.ContainsKey(x.Id)))
        {
            var values = state.Filters[filter.Id];
            if (!DashboardModel.Fits(model, filter))
            {
                throw new RuleException("Tile.FilterGone"); // never a number that is not limited although it looks so
            }

            if (filter.Kind == FilterControl.Period && tile.Period is not null)
            {
                continue; // it says its own period
            }

            if (!Reaches(filter.Column))
            {
                unreached.Add(filter.Label ?? model.Columns[filter.Column].Name);
                continue;
            }

            switch (filter.Kind)
            {
                case FilterControl.Period:
                    var (kind, from, to) = FilterValues.Period(values[0]);
                    Within(new QueryPeriod(filter.Column, kind, from, to));
                    break;
                case FilterControl.Range:
                    var (least, most) = FilterValues.Range(values[0]);
                    Between(filter.Column, least?.ToString(CultureInfo.InvariantCulture), most?.ToString(CultureInfo.InvariantCulture));
                    break;
                default:
                    filters.Add(new QueryFilter(filter.Column, FilterKind.In, values));
                    break;
            }
        }

        foreach (var point in state.Clicks.Where(x => x.Tile != tile.Id).SelectMany(state.ReachingFrom).Concat(state.Paths.GetValueOrDefault(tile.Id) ?? []).Concat(more).Distinct())
        {
            if (!model.Columns.TryGetValue(point.Dimension.Column, out var column) || !model.IsOpen(column))
            {
                throw new RuleException("Dashboard.Filter");
            }

            if (!Reaches(column.Id))
            {
                unreached.Add(column.Name);
            }
            else if (point.Days is { } days)
            {
                Within(new QueryPeriod(column.Id, PeriodKind.Between, days.From, days.To));
            }
            else
            {
                filters.Add(new QueryFilter(column.Id, FilterKind.In, [point.Key ?? ""]));
            }
        }

        return new Asked(new DataQuery { Measures = tile.Measures, Period = period, Filters = filters }, [.. unreached.Distinct()]);

        bool Reaches(long column) => facts.All(x => model.Paths(x, model.Columns[column].DataTableId).Count == 1);

        void Between(long column, string? least, string? most)
        {
            filters.AddRange(least is null ? [] : [new QueryFilter(column, FilterKind.AtLeast, [least])]);
            filters.AddRange(most is null ? [] : [new QueryFilter(column, FilterKind.AtMost, [most])]);
        }

        // one stretch of days is the period of the query, so that a comparison looks back from it; a second one on the same date narrows it
        void Within(QueryPeriod next)
        {
            var (from, to) = PeriodRules.Days(next, reader.Today);
            if (from > to)
            {
                throw new RuleException("Query.PeriodOrder");
            }

            if (period is null)
            {
                period = next;
                return;
            }

            if (period.Column == next.Column)
            {
                var (first, last) = PeriodRules.Days(period, reader.Today);
                first = first is null || from > first ? from ?? first : first;
                last = last is null || to < last ? to ?? last : last;
                if (first is null || last is null || first <= last)
                {
                    period = new QueryPeriod(next.Column, PeriodKind.Between, first, last);
                    return;
                }
            }

            Between(next.Column, from?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), to?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
    }
}
