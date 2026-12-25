using MatBi.Core;
using MatBi.Core.Data;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace MatBi.Infrastructure.Loading;

/// <summary>Writes a table anew when a column gets another type. All in one transaction: a value that does not fit leaves the table as it was.</summary>
internal sealed class TableRewriter(MatBiDbContext db)
{
    /// <summary>Changes the rows and the table, not the column itself; the caller has done that and saves everything with this call.</summary>
    public async Task ChangeTypeAsync(DataTable table, DataColumn column, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        await LockAsync(db, table, cancel);
        var (connection, inner) = Connection(db);
        var columns = table.Columns.Where(x => x.Formula is null).OrderBy(x => x.Number).ToList();
        var (old, fresh, own) = (table.Physical!, TableStore.NewName(table.Id), table.Kind == TableKind.Own);
        await TableStore.CreateAsync(connection, fresh, columns.Select(x => (x.Number, x.Type)), cancel, own, inner);
        await using (var from = new NpgsqlConnection(db.Database.GetConnectionString()))
        {
            await from.OpenAsync(cancel);
            var names = string.Join(", ", columns.Select(x => TableStore.Column(x.Number)).Prepend(own ? "id" : "0::bigint"));
            await using var command = new NpgsqlCommand($"select {names} from {TableStore.Table(old)}{(own ? " order by id" : "")}", from) { CommandTimeout = 600 };
            await using var rows = await command.ExecuteReaderAsync(cancel);
            await using var copy = await connection.BeginBinaryImportAsync($"copy {TableStore.Table(fresh)} ({(own ? names : names["0::bigint, ".Length..])}) from stdin (format binary)", cancel);
            copy.Timeout = TimeSpan.FromMinutes(10);
            for (var row = 1L; await rows.ReadAsync(cancel); row++)
            {
                await copy.StartRowAsync(cancel);
                if (own)
                {
                    await TableStore.WriteAsync(copy, rows.GetInt64(0), ColumnType.Whole, cancel);
                }

                for (var i = 0; i < columns.Count; i++)
                {
                    var raw = rows.IsDBNull(i + 1) ? null : rows.GetValue(i + 1);
                    if (!Values.TryRead(raw, columns[i].Type, columns[i].Notation, TimeZoneInfo.Utc, out var value))
                    {
                        var text = Values.Text(raw!);
                        throw new RuleException("Load.DoesNotFit", "Type", column.Name, row, text.Length > 40 ? text[..40] + "…" : text);
                    }

                    await TableStore.WriteAsync(copy, value, columns[i].Type, cancel);
                }
            }

            await copy.CompleteAsync(cancel);
        }

        if (own)
        {
            await TableStore.RunAsync(connection, $"select setval(pg_get_serial_sequence('{TableStore.Table(fresh)}', 'id'), greatest((select max(id) from {TableStore.Table(fresh)}), 1))", cancel, inner);
        }

        await TableStore.RunAsync(connection, "drop table " + TableStore.Table(old), cancel, inner);
        table.Physical = fresh;
        await db.SaveAsync(cancel);
        await ModelChecks.AfterChangeAsync(db, table.Id, cancel);
        await transaction.CommitAsync(cancel);
    }

    /// <summary>Keeps runs and other people away from the table until the transaction ends.</summary>
    /// <exception cref="RuleException">An import is running.</exception>
    public static async Task LockAsync(MatBiDbContext db, DataTable table, CancellationToken cancel)
    {
        await db.Database.ExecuteSqlAsync($"set local lock_timeout = '20s'", cancel);
        var physical = await db.Database.SqlQuery<string?>($"select \"Physical\" as \"Value\" from \"DataTable\" where \"Id\" = {table.Id} for update").ToListAsync(cancel);
        if (await db.ImportRuns.AnyAsync(x => x.Import!.DataTableId == table.Id && x.State == RunState.Running, cancel))
        {
            throw new RuleException("Rule.ImportRuns");
        }

        if (physical is not [var now] || now != table.Physical)
        {
            throw new ConflictException();
        }
    }

    public static (NpgsqlConnection Connection, NpgsqlTransaction Transaction) Connection(MatBiDbContext db) =>
        ((NpgsqlConnection)db.Database.GetDbConnection(), (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction());
}
