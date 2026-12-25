using MatBi.Core;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using Npgsql;

namespace MatBi.Infrastructure.Model;

/// <summary>One page of the rows behind a number.</summary>
public sealed record RowsBehind(string Table, IReadOnlyList<ResultDimension> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows, long Total, int Page);

/// <summary>Answers queries over one connection, with the model and the rights of one person at one moment.</summary>
internal sealed class QueryReader(ModelSnapshot model, NpgsqlConnection connection, DateOnly today)
{
    /// <summary>The rows behind a number, on one page.</summary>
    public const int RowsOnPage = 50;

    private sealed record Limited(int Dimension, IReadOnlyList<object?> Keys, bool Rest);

    public ModelSnapshot Model => model;

    public DateOnly Today => today;

    public async Task<QueryResult> RunAsync(DataQuery query, CancellationToken cancel)
    {
        QueryService.Check(model, query);
        var limit = query.Limit == 0 ? QueryService.UsualLimit : query.Limit;
        var (built, rows) = query.Tops.Count == 0 ? await RowsAsync(query, limit + 1, cancel) : await TopsAsync(query, limit + 1, cancel);
        ResultRow? total = null;
        if (query.Total && query.Dimensions.Count > 0 && query.Measures.Count > 0)
        {
            var whole = query.Period is not null && (query.Compare != Compare.PreviousPeriod || built is { From: not null, To: not null });
            total = (await RowsAsync(query with { Dimensions = [], Tops = [], Offset = 0, Sort = null, Compare = whole ? query.Compare : Compare.None }, null, cancel)).Rows.Single();
            total = total with { Compared = built.Compared && !whole ? [.. query.Measures.Select(_ => (object?)null)] : total.Compared };
        }

        return new QueryResult(
            [.. query.Dimensions.Select((x, i) => Describe(x, built.Dimensions[i]))],
            [.. query.Measures.Select(x => model.Measures[x]).Select(x => new ResultMeasure(x.Id, x.Name, x.Format, x.Decimals, x.Currency))],
            [.. rows.Take(limit)], total, rows.Count > limit, built.From, built.To);
    }

    /// <summary>The rows of a table that meet the period, the filters and the rights.</summary>
    /// <param name="query">Only its period and its filters count.</param>
    public async Task<RowsBehind> BehindAsync(DataQuery query, long table, IReadOnlyList<long> columns, int page, CancellationToken cancel)
    {
        query = new DataQuery { Period = query.Period, Filters = query.Filters, Dimensions = [.. columns.Select(x => new QueryDimension(x))] };
        if (query.Filters.Select(x => x.Column).Concat(columns).Any(x => !model.Columns.TryGetValue(x, out var column) || !model.IsOpen(column)) || !model.IsOpen(model.Tables[table]))
        {
            throw new RuleException("Query.Unknown");
        }

        page = Math.Clamp(page, 1, 100_000);
        var (sql, arguments, types) = new QueryBuilder(model, query with { Dimensions = [] }, today).Behind(table, columns, RowsOnPage, (page - 1) * RowsOnPage);
        await using var command = arguments.Command(sql, connection, null);
        await using var reader = await command.ExecuteReaderAsync(cancel);
        var (rows, total) = (new List<IReadOnlyList<object?>>(), 0L);
        while (await reader.ReadAsync(cancel))
        {
            total = reader.GetInt64(0);
            rows.Add(await ReadAsync(reader, types, 1, cancel));
        }

        return new RowsBehind(model.NameOf(model.Tables[table]), [.. columns.Select((x, i) => Describe(new QueryDimension(x), types[i]))], rows, total, page);
    }

    public Task<BuiltQuery> BuildAsync(DataQuery query, int? limit, CancellationToken cancel) =>
        new QueryBuilder(model, query, today).BuildAsync(async (sql, arguments) =>
        {
            await using var command = arguments.Command(sql, connection, null);
            await using var reader = await command.ExecuteReaderAsync(cancel);
            return await reader.ReadAsync(cancel) && !await reader.IsDBNullAsync(0, cancel) ? (reader.GetFieldValue<DateOnly>(0), reader.GetFieldValue<DateOnly>(1)) : (null, null);
        }, limit);

    private ResultDimension Describe(QueryDimension dimension, ColumnType type) => new(dimension.Column, model.Columns[dimension.Column].Name, model.NameOf(model.TableOf(model.Columns[dimension.Column])), type, dimension.Grain);

    private async Task<(BuiltQuery Built, List<ResultRow> Rows)> RowsAsync(DataQuery query, int? limit, CancellationToken cancel)
    {
        var built = await BuildAsync(query, limit, cancel);
        await using var command = built.Arguments.Command(built.Sql, connection, null);
        await using var reader = await command.ExecuteReaderAsync(cancel);
        var rows = new List<ResultRow>();
        var types = built.Dimensions.Concat(built.Measures).Concat(built.Compared ? built.Measures : []).ToList();
        while (await reader.ReadAsync(cancel))
        {
            var row = await ReadAsync(reader, types, 0, cancel);
            var (keys, values) = (built.Dimensions.Count, built.Measures.Count);
            rows.Add(new ResultRow(row[..keys], row[keys..(keys + values)], row[(keys + values)..]));
        }

        return (built, rows);
    }

    private static async Task<object?[]> ReadAsync(NpgsqlDataReader reader, IReadOnlyList<ColumnType> types, int first, CancellationToken cancel)
    {
        var row = new object?[types.Count];
        for (var i = 0; i < row.Length; i++)
        {
            row[i] = await reader.IsDBNullAsync(i + first, cancel) ? null : types[i] == ColumnType.Date ? reader.GetFieldValue<DateOnly>(i + first) : reader.GetValue(i + first);
        }

        return row;
    }

    /// <summary>
    /// Finds the largest values first and then asks for them and for everything else apart, so that also an average or a share of "everything else" comes from its rows.
    /// The lines come in the order of the largest values, everything else at the end.
    /// </summary>
    private async Task<(BuiltQuery Built, List<ResultRow> Rows)> TopsAsync(DataQuery query, int limit, CancellationToken cancel)
    {
        var (width, limited) = (query.Dimensions.Count, new List<Limited>());
        var byMeasure = query.Sort is { } sort && sort.Column >= width && sort.Column < width + query.Measures.Count ? sort.Column - width : (int?)null;
        foreach (var top in query.Tops)
        {
            var ranking = new DataQuery
            {
                Measures = [query.Measures[byMeasure ?? 0]], Dimensions = [query.Dimensions[top.Dimension]], Filters = query.Filters, Period = query.Period, Sort = new QuerySort(1, byMeasure is null || query.Sort!.Descending),
            };
            var keys = (await RowsAsync(ranking, top.Count + 1, cancel)).Rows.Select(x => x.Keys[0]).ToList();
            limited.Add(new Limited(top.Dimension, [.. keys.Take(top.Count)], keys.Count > top.Count && top.Rest));
        }

        BuiltQuery? first = null;
        var rows = new List<ResultRow>();
        for (var rest = 0; rest < 1 << width; rest++)
        {
            if (Enumerable.Range(0, width).Any(x => (rest & 1 << x) != 0 && !limited.Exists(y => y.Dimension == x && y.Rest)))
            {
                continue;
            }

            var part = query with
            {
                Tops = [], Dimensions = [.. query.Dimensions.Where((_, i) => (rest & 1 << i) == 0)], Sort = rest == 0 ? query.Sort : null,
                Filters = [.. query.Filters, .. limited.Select(x => new QueryFilter(query.Dimensions[x.Dimension].Column, (rest & 1 << x.Dimension) == 0 ? FilterKind.In : FilterKind.NotIn, [.. x.Keys.Select(y => y is null ? "" : Values.Text(y))]))],
            };
            var (built, found) = await RowsAsync(part, limit, cancel);
            first ??= built;
            foreach (var row in found)
            {
                var (keys, at) = (new object?[width], 0);
                for (var i = 0; i < width; i++)
                {
                    keys[i] = (rest & 1 << i) == 0 ? row.Keys[at++] : null;
                }

                rows.Add(row with { Keys = keys, Rest = rest });
            }
        }

        // each dimension has its own order: the ranking, else the one the lines came in
        var orders = Enumerable.Range(0, width).Select(i => (query.Sort?.Column == i ? null : limited.Find(x => x.Dimension == i)?.Keys) ?? [.. rows.Where(x => !x.IsRest(i)).Select(x => x.Keys[i])])
            .Select(keys => keys.Select(Place).Distinct().Select((x, i) => (x, i)).ToDictionary(x => x.x, x => x.i)).ToList();
        var ordered = rows.OrderBy(x => At(x, 0));
        for (var i = 1; i < width; i++)
        {
            var dimension = i;
            ordered = ordered.ThenBy(x => At(x, dimension));
        }

        return (first!, [.. ordered]);

        int At(ResultRow row, int dimension) => row.IsRest(dimension) ? int.MaxValue : orders[dimension].GetValueOrDefault(Place(row.Keys[dimension]), int.MaxValue - 1);
    }

    /// <summary>A key as something that can be looked up.</summary>
    internal static string Place(object? key) => key is null ? "\0" : Values.Text(key);
}
