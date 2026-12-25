using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Loading;
using MatBi.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBi.Infrastructure.Model;

/// <summary>
/// The one way to numbers, for pages, dashboards, exports, alarms, the API and the AI. It checks every part of a query against the model as the person may see it, reads in a read-only
/// transaction with a limit for time and lines, and never answers with a number the rights on rows leave out: when a rule cannot be applied there is no answer.
/// </summary>
public sealed class QueryService(MatBiDbContext db, WorkspaceService workspaces, TimeProvider clock)
{
    public const int UsualLimit = 1000;
    public const int MostLines = 10_000;

    /// <summary>For a file somebody takes away.</summary>
    public const int MostInFile = 50_000;

    /// <summary>No query reads longer.</summary>
    private const int Seconds = 30;

    internal DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), LocalTime.Zone).DateTime);

    /// <exception cref="RuleException">What is wrong with the query, as a sentence for the person.</exception>
    public Task<QueryResult> RunAsync(Person person, long workspace, DataQuery query, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return ReadAsync(person, workspace, reader => reader.RunAsync(query, cancel), model => Check(model, query), cancel);
    }

    /// <summary>Several questions at one moment, with the rights of the person on every one of them.</summary>
    /// <param name="first">Runs before anything is read.</param>
    internal async Task<T> ReadAsync<T>(Person person, long workspace, Func<QueryReader, Task<T>> read, Action<ModelSnapshot>? first = null, CancellationToken cancel = default) =>
        await ReadAsync(Reading.Of(person, workspace, (await workspaces.OpenAsync(person, workspace, cancel: cancel)).Level), read, first, cancel);

    /// <param name="reading">Whoever hands it over has checked the access.</param>
    internal async Task<T> ReadAsync<T>(Reading reading, Func<QueryReader, Task<T>> read, Action<ModelSnapshot>? first = null, CancellationToken cancel = default)
    {
        try
        {
            return await ReadAsync(db, async () =>
            {
                var model = await ModelSnapshot.LoadAsync(db, reading, cancel);
                first?.Invoke(model);
                return model;
            }, (model, connection) => read(new QueryReader(model, connection, Today)), cancel);
        }
        catch (RuleException ex) when (!reading.Edits && (ex.Key.StartsWith("Formula.", StringComparison.Ordinal) || ex.Key is "Query.KeyTwice" or "Query.Broken" or "Query.NotLoaded"))
        {
            throw new RuleException("Query.NotNow"); // names a formula or a table the person need not know, and cannot put right
        }
    }

    /// <summary>The values of a column the person may see, for lists to choose from.</summary>
    public async Task<IReadOnlyList<object?>> ValuesAsync(Person person, long workspace, long column, string? search = null, int limit = 200, CancellationToken cancel = default)
    {
        var filters = string.IsNullOrWhiteSpace(search) ? [] : new[] { new QueryFilter(column, FilterKind.Contains, [search.Trim()]) };
        return [.. (await RunAsync(person, workspace, new DataQuery { Dimensions = [new QueryDimension(column)], Filters = filters, Limit = limit }, cancel)).Rows.Select(x => x.Keys[0])];
    }

    /// <summary>Whether the person may ask this, without reading a row.</summary>
    /// <exception cref="RuleException">What is wrong with the query.</exception>
    public Task CheckAsync(Person person, long workspace, DataQuery query, CancellationToken cancel = default) => CheckAsync(person, workspace, query, [], cancel);

    /// <param name="more">Measures nobody has saved yet.</param>
    internal async Task CheckAsync(Person person, long workspace, DataQuery query, IReadOnlyList<Measure> more, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(query);
        var level = (await workspaces.OpenAsync(person, workspace, cancel: cancel)).Level;
        var model = (await ModelSnapshot.LoadAsync(db, workspace, person, level, cancel)).With(more);
        Check(model, query);
        try
        {
            _ = new QueryBuilder(model, query, Today).Types();
        }
        catch (RuleException) when (level < WorkspaceLevel.Edit)
        {
            throw new RuleException("Query.NotNow");
        }
    }

    /// <summary>Whether a query makes sense, before anything is read. What the person may not see is as unknown as what does not exist.</summary>
    internal static void Check(ModelSnapshot model, DataQuery query)
    {
        var columns = query.Dimensions.Select(x => x.Column).Concat(query.Filters.Select(x => x.Column)).Concat(query.Period is { } period ? [period.Column] : []);
        if (!columns.All(x => model.Columns.TryGetValue(x, out var column) && model.IsOpen(column)) || !query.Measures.All(x => model.Measures.TryGetValue(x, out var measure) && model.IsOpen(measure)))
        {
            throw new RuleException("Query.Unknown");
        }

        if (query.Measures.Count == 0 && query.Dimensions.Count == 0)
        {
            throw new RuleException("Query.Empty");
        }

        if (query.Measures.Count > 10 || query.Dimensions.Count > 4 || query.Filters.Count > 20 || query.Filters.Any(x => x.Values.Count > 500) || query.Limit is < 0 or > MostInFile || query.Offset is < 0 or > 10_000_000)
        {
            throw new RuleException("Query.TooMuch");
        }

        if (!Enum.IsDefined(query.Compare) || query.Period is { } chosen && !Enum.IsDefined(chosen.Kind)
            || query.Tops.Any(x => x.Count is < 1 or > 200 || x.Dimension < 0 || x.Dimension >= query.Dimensions.Count || query.Dimensions[x.Dimension].Grain != TimeGranularity.None)
            || query.Tops.Count > 0 && (query.Measures.Count == 0 || query.Offset > 0 || query.Tops.DistinctBy(x => x.Dimension).Count() < query.Tops.Count))
        {
            throw new RuleException("Query.Unknown");
        }
    }

    /// <summary>Reads in a transaction that can change nothing. When an import has put new rows in place in between, it begins again with the model of now.</summary>
    internal static async Task<T> ReadAsync<T>(MatBiDbContext db, Func<Task<ModelSnapshot>> load, Func<ModelSnapshot, NpgsqlConnection, Task<T>> read, CancellationToken cancel)
    {
        for (var attempt = 1; ; attempt++)
        {
            var model = await load();
            await using var connection = new NpgsqlConnection(db.Database.GetConnectionString());
            await connection.OpenAsync(cancel);
            await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancel);
            try
            {
                await TableStore.RunAsync(connection, $"set transaction read only; set local statement_timeout = '{Seconds}s'; set local lock_timeout = '10s'; set local work_mem = '32MB'", cancel, transaction);
                return await read(model, connection);
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn && attempt < 4)
            {
                // look up where the rows lie now
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.QueryCanceled or PostgresErrorCodes.LockNotAvailable && !cancel.IsCancellationRequested)
            {
                throw new RuleException("Query.TooSlow");
            }
            catch (Exception ex) when (ex is PostgresException or OverflowException or InvalidCastException)
            {
                throw new RuleException("Query.Failed"); // the message of the database could hold a value
            }
        }
    }

    internal Task<BuiltQuery> BuildAsync(NpgsqlConnection connection, ModelSnapshot model, DataQuery query, int? limit, CancellationToken cancel) => new QueryReader(model, connection, Today).BuildAsync(query, limit, cancel);
}
