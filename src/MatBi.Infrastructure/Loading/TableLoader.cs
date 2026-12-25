using MatBi.Core;
using MatBi.Core.Data;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace MatBi.Infrastructure.Loading;

/// <summary>Loads only what is new.</summary>
/// <param name="NewBy">Only rows above the highest value of this column come in.</param>
/// <param name="KeyBy">A newer row replaces the older one with the same value in this column. Null: rows are only added.</param>
public sealed record Growth(string NewBy, string? KeyBy);

/// <summary>
/// Brings the rows of a source into a table. They always go into a new physical table first; only when the last row is there, one short transaction makes them the
/// table (or adds them to it) together with the columns. Whatever goes wrong before leaves everything as it was.
/// </summary>
internal sealed class TableLoader(MatBiDbContext db, TimeProvider clock)
{
    /// <summary>Once a week all rows come again, even when a source says that nothing has changed: a restored backup over there leaves no trace among the changes.</summary>
    private static readonly TimeSpan FullEvery = TimeSpan.FromDays(7);

    /// <param name="Key">The number of the column whose rows are replaced.</param>
    /// <param name="Gone">Values of that column whose rows go without others in their place.</param>
    private sealed record Appending(int? Key, IReadOnlyList<object>? Gone = null);

    /// <summary>More or fewer rows are there than the source counts. Then everything is loaded again.</summary>
    private sealed class CountDiffersException : Exception;

    /// <summary>What happens with one column of the source.</summary>
    private sealed record Plan(int Source, DataColumn Column, bool IsNew, ColumnType Before, ColumnType Type, Notation Notation);

    /// <param name="growth">Only new rows come in. Null replaces the whole table.</param>
    /// <returns>How many rows came in.</returns>
    public async Task<long> LoadAsync(long id, RowSource source, Growth? growth, TimeZoneInfo zone, CancellationToken cancel)
    {
        try
        {
            return await LoadOnceAsync(id, source, growth, zone, false, cancel);
        }
        catch (CountDiffersException)
        {
            return await LoadOnceAsync(id, source, growth, zone, true, cancel);
        }
    }

    private async Task<long> LoadOnceAsync(long id, RowSource source, Growth? growth, TimeZoneInfo zone, bool all, CancellationToken cancel)
    {
        db.ChangeTracker.Clear();
        var table = await db.DataTables.AsNoTracking().Include(x => x.Columns).SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw new RuleException("Load.Changed");
        var newBy = growth?.NewBy;
        var append = newBy is not null && table.Physical is not null;
        await using var connection = new NpgsqlConnection(db.Database.GetConnectionString());
        await connection.OpenAsync(cancel);
        object? above = null;
        if (append && table.Columns.FirstOrDefault(x => x.SourceName == newBy && x.Formula is null) is { } known)
        {
            above = await TableStore.HighestAsync(connection, table.Physical!, known.Number, cancel);
            above = above is DateTime day && known.Type == ColumnType.Date ? DateOnly.FromDateTime(day) : above;
            source.Above = above is null or string or bool ? null : (known.SourceName, above);
        }

        var changing = source as IChangingSource;
        var last = changing is null || all || table.Physical is null ? null : await db.Imports.AsNoTracking().IgnoreQueryFilters().Where(x => x.DataTableId == id && x.FullAt > clock.GetUtcNow().UtcDateTime - FullEvery).Select(x => new { x.State, x.Shape }).FirstOrDefaultAsync(cancel);
        if (changing is not null)
        {
            changing.Since = last?.State;
        }

        var reader = await source.OpenAsync(cancel);
        if (changing is { Since: not null } && changing.Shape != last!.Shape)
        {
            await reader.DisposeAsync();
            changing.Since = null; // the rows have another shape now
            reader = await source.OpenAsync(cancel);
        }

        append |= changing is { Full: false };
        try
        {
            if (reader.Columns.Count == 0)
            {
                throw new RuleException("Load.Empty");
            }

            var found = new Recognised[reader.Columns.Count];
            for (var i = 0; i < found.Length; i++)
            {
                found[i] = new(reader.Columns[i].Type, Notation.Automatic);
            }

            if (reader.Columns.Any(x => x.Type is null))
            {
                await RecogniseAsync(reader, found, cancel);
                await reader.DisposeAsync();
                reader = await source.OpenAsync(cancel);
            }

            var plans = Match(table, reader.Columns, found, append);
            Plan? newColumn = null;
            if (newBy is not null)
            {
                newColumn = plans.FirstOrDefault(x => x.Column.SourceName == newBy && !(append && x.IsNew)) ?? throw new RuleException("Load.NewByMissing", null, newBy);
                if (newColumn.Type is ColumnType.Text or ColumnType.YesNo)
                {
                    throw new RuleException("Load.NewByType", null, newBy);
                }
            }

            var key = growth?.KeyBy is not { } keyBy ? null : plans.FirstOrDefault(x => x.Column.SourceName == keyBy && !(append && x.IsNew)) ?? throw new RuleException("Load.KeyMissing", null, keyBy);
            var fresh = TableStore.NewName(id);
            try
            {
                // columns the source no longer has stay in the table, empty
                var gone = table.Columns.Where(x => x.Formula is null && plans.All(p => p.Column.Number != x.Number)).ToList();
                await TableStore.CreateAsync(connection, fresh, [.. plans.Select(x => (x.Column.Number, x.Type)), .. gone.Select(x => (x.Number, x.Type))], cancel);
                var rows = await CopyAsync(connection, fresh, reader, plans, newColumn, above, zone, cancel);
                if (key is not null)
                {
                    rows -= await TableStore.DropOlderAsync(connection, fresh, key.Column.Number, newColumn!.Column.Number, cancel);
                }

                if (changing is not null)
                {
                    int Number(string name) => plans.First(x => x.Column.SourceName == name).Column.Number;
                    if (rows > 0 && !await TableStore.StandsOnceAsync(connection, fresh, Number(changing.Key), cancel))
                    {
                        throw new RuleException("Load.App.Twice"); // the pages do not fit together
                    }

                    await SwapAsync(table, plans, fresh, rows, append ? new Appending(Number(changing.Group), changing.Changes.Gone) : null, changing, cancel);
                    return rows;
                }

                await SwapAsync(table, plans, fresh, rows, append ? new Appending(key?.Column.Number) : null, null, cancel);
                return rows;
            }
            catch
            {
                await TableStore.RunAsync(connection, "drop table if exists " + TableStore.Table(fresh), CancellationToken.None);
                throw;
            }
        }
        finally
        {
            await reader.DisposeAsync();
        }
    }

    private static async Task RecogniseAsync(RowReader reader, Recognised[] found, CancellationToken cancel)
    {
        var recognisers = reader.Columns.Select(x => x.Type is null ? new TypeRecogniser() : null).ToArray();
        while (await reader.NextAsync(cancel))
        {
            for (var i = 0; i < recognisers.Length; i++)
            {
                recognisers[i]?.Add(reader.Value(i));
            }
        }

        for (var i = 0; i < recognisers.Length; i++)
        {
            found[i] = recognisers[i]?.Result ?? found[i];
        }
    }

    /// <summary>Finds the column of the table for every column of the source, by its name. What a person fixed counts more than what the values say.</summary>
    private static List<Plan> Match(DataTable table, IReadOnlyList<ReadColumn> columns, Recognised[] found, bool append)
    {
        var loaded = table.Columns.Where(x => x.Formula is null).ToList();
        var names = table.Columns.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (number, position) = (table.Columns.Select(x => x.Number).DefaultIfEmpty().Max(), table.Columns.Select(x => x.Position).DefaultIfEmpty().Max());
        var known = columns.Select(x => loaded.Find(y => y.SourceName == x.Name)).ToArray();
        for (var i = 0; i < known.Length; i++)
        {
            known[i] ??= loaded.Find(x => x.SourceName.Equals(columns[i].Name, StringComparison.OrdinalIgnoreCase) && !known.Contains(x));
        }

        var plans = new List<Plan>();
        for (var i = 0; i < columns.Count; i++)
        {
            if (known[i] is { } column)
            {
                var type = column.TypeFixed || append ? column.Type : found[i].Type is { } seen ? TypeRecogniser.Keep(column.Type, seen) : column.Type;
                plans.Add(new Plan(i, column, false, column.Type, type, column is { TypeFixed: true, Notation: not Notation.Automatic } ? column.Notation : found[i].Notation));
                continue;
            }

            var added = new DataColumn { SourceName = columns[i].Name, Name = RowReader.Free((columns[i].Label ?? columns[i].Name).Replace('[', '(').Replace(']', ')'), names), Number = ++number, Position = ++position, Type = found[i].Type ?? ColumnType.Text, Hidden = columns[i].Hidden };
            plans.Add(new Plan(i, added, true, added.Type, added.Type, found[i].Notation));
        }

        return loaded.Count + plans.Count(x => x.IsNew) > Limits.Columns ? throw new RuleException("Load.TooManyColumns", null, Limits.Columns) : plans;
    }

    private static async Task<long> CopyAsync(NpgsqlConnection connection, string fresh, RowReader reader, List<Plan> plans, Plan? newColumn, object? above, TimeZoneInfo zone, CancellationToken cancel)
    {
        var rows = 0L;
        var names = string.Join(", ", plans.Select(x => TableStore.Column(x.Column.Number)));
        await using var copy = await connection.BeginBinaryImportAsync($"copy {TableStore.Table(fresh)} ({names}) from stdin (format binary)", cancel);
        copy.Timeout = TimeSpan.FromMinutes(10);
        while (await reader.NextAsync(cancel))
        {
            if (above is not null && (Read(reader, newColumn!, zone) is not IComparable value || value.CompareTo(above) <= 0))
            {
                continue;
            }

            await copy.StartRowAsync(cancel);
            foreach (var plan in plans)
            {
                await TableStore.WriteAsync(copy, Read(reader, plan, zone), plan.Type, cancel);
            }

            rows++;
        }

        await copy.CompleteAsync(cancel);
        return rows;
    }

    private static object? Read(RowReader reader, Plan plan, TimeZoneInfo zone)
    {
        var raw = reader.Value(plan.Source);
        if (Values.TryRead(raw, plan.Type, plan.Notation, zone, out var value))
        {
            return value;
        }

        var text = Values.Text(raw!);
        throw new RuleException("Load.DoesNotFit", null, plan.Column.Name, reader.Row, text.Length > 40 ? text[..40] + "…" : text);
    }

    private async Task SwapAsync(DataTable before, List<Plan> plans, string fresh, long rows, Appending? append, IChangingSource? changing, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        await db.Database.ExecuteSqlAsync($"set local lock_timeout = '60s'", cancel);
        await db.Database.ExecuteSqlAsync($"select 1 from \"DataTable\" where \"Id\" = {before.Id} for update", cancel);
        var table = await db.DataTables.Include(x => x.Columns).SingleOrDefaultAsync(x => x.Id == before.Id, cancel);
        if (table is null || table.Physical != before.Physical)
        {
            throw new RuleException("Load.Changed");
        }

        foreach (var plan in plans)
        {
            if (plan.IsNew)
            {
                table.Columns.Add(plan.Column);
                continue;
            }

            var column = table.Columns.SingleOrDefault(x => x.Number == plan.Column.Number);
            if (column is null || column.Type != plan.Before || column.TypeFixed != plan.Column.TypeFixed || column.Notation != plan.Column.Notation)
            {
                throw new RuleException("Load.Changed");
            }

            (column.Type, column.Missing) = (plan.Type, false);
        }

        foreach (var column in table.Columns.Where(x => x.Formula is null && plans.All(p => p.Column.Number != x.Number)))
        {
            column.Missing = true;
        }

        if (append is not null)
        {
            foreach (var plan in plans.Where(x => x.IsNew))
            {
                await ExecuteAsync($"alter table {TableStore.Table(table.Physical!)} add column {TableStore.Column(plan.Column.Number)} {TableStore.SqlType(plan.Type)}", cancel);
            }

            if (append.Key is { } key)
            {
                var name = TableStore.Column(key);
                rows -= changing is null ? await ExecuteAsync($"delete from {TableStore.Table(table.Physical!)} o using {TableStore.Table(fresh)} n where o.{name} = n.{name}", cancel)
                    : await TableStore.DropGroupsAsync((NpgsqlConnection)db.Database.GetDbConnection(), (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction(), table.Physical!, fresh, key, append.Gone ?? [], cancel);
            }

            var names = string.Join(", ", plans.Select(x => TableStore.Column(x.Column.Number)));
            await ExecuteAsync($"insert into {TableStore.Table(table.Physical!)} ({names}) select {names} from {TableStore.Table(fresh)}", cancel);
            await ExecuteAsync($"drop table {TableStore.Table(fresh)}", cancel);
            table.Rows += rows;
        }
        else
        {
            if (table.Physical is not null)
            {
                await ExecuteAsync("drop table if exists " + TableStore.Table(table.Physical), cancel);
            }

            (table.Physical, table.Rows) = (fresh, rows);
        }

        if (changing is not null)
        {
            if (append is not null && changing.Changes.Total is { } total && total != table.Rows)
            {
                throw new CountDiffersException();
            }

            // in the same step as the rows, so that the two always belong together
            var (state, shape, full) = (changing.Changes.State, changing.Shape, append is null ? clock.GetUtcNow().UtcDateTime : (DateTime?)null);
            await db.Imports.IgnoreQueryFilters().Where(x => x.DataTableId == table.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.State, state).SetProperty(y => y.Shape, shape).SetProperty(y => y.FullAt, y => full ?? y.FullAt), cancel);
        }

        table.LoadedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(cancel);
        await ModelChecks.AfterChangeAsync(db, table.Id, cancel);
        await transaction.CommitAsync(cancel);
    }

    private Task<int> ExecuteAsync(string sql, CancellationToken cancel) =>
        TableStore.RunAsync((NpgsqlConnection)db.Database.GetDbConnection(), sql, cancel, (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction());
}
