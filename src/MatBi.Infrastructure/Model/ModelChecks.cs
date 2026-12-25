using MatBi.Core.Data;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Loading;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBi.Infrastructure.Model;

/// <summary>What follows from other rows in a table. It belongs into the same transaction, so that no query ever meets a key twice without knowing it.</summary>
internal static class ModelChecks
{
    /// <summary>Checks the keys of the table and marks the calculated tables and the alarms that use it.</summary>
    public static async Task AfterChangeAsync(MatBiDbContext db, long table, CancellationToken cancel)
    {
        var workspace = await db.DataTables.IgnoreQueryFilters().Where(x => x.Id == table).Select(x => x.WorkspaceId).SingleAsync(cancel);
        var model = await ModelSnapshot.LoadAsync(db, workspace, null, WorkspaceLevel.Manage, cancel);
        if (!model.Tables.TryGetValue(table, out var changed))
        {
            return; // the workspace was deleted meanwhile
        }

        var (connection, transaction) = TableRewriter.Connection(db);
        foreach (var edge in model.Relationships.Where(x => x.ToTableId == table))
        {
            var problem = await IsUniqueAsync(connection, transaction, changed, model.Columns[edge.ToColumnId], cancel) ? null : "Join.KeyTwice";
            if (problem != edge.Problem)
            {
                await db.Relationships.Where(x => x.Id == edge.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.Problem, problem), cancel);
            }
        }

        var stale = model.Tables.Values.Where(x => x.Id != table && x.Query is { } query && model.TablesRead(query).Contains(table)).Select(x => x.Id).ToList();
        if (stale.Count > 0)
        {
            await db.DataTables.Where(x => stale.Contains(x.Id)).ExecuteUpdateAsync(x => x.SetProperty(y => y.Stale, true), cancel);
        }

        await Alarms.AlarmService.AfterChangeAsync(db, model, workspace, table, cancel);
    }

    /// <summary>Whether every value of a column stands there only once. Empty ones do not count.</summary>
    public static async Task<bool> IsUniqueAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, DataTable table, DataColumn column, CancellationToken cancel)
    {
        if (table.Physical is null || column.Formula is not null)
        {
            return true;
        }

        var name = TableStore.Column(column.Number);
        await using var command = new NpgsqlCommand($"select not exists (select 1 from {TableStore.Table(table.Physical)} where {name} is not null group by {name} having count(*) > 1)", connection, transaction) { CommandTimeout = 600 };
        return (bool)(await command.ExecuteScalarAsync(cancel))!;
    }
}
