using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Imports;
using MatBi.Infrastructure.Loading;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MatBi.Infrastructure.Tables;

/// <summary>A table as a person sees it. The import is only named to those who may change the workspace.</summary>
public sealed record TableView(long Id, string Name, string? Description, TableKind Kind, long Rows, int Columns, DateTime? LoadedAt, long? ImportId, bool Running, bool Failed, CalendarSettings? Calendar, uint Version);

public sealed record ColumnView(long Id, string Name, string SourceName, ColumnType Type, bool TypeFixed, Notation Notation, bool Missing, bool Calculated, uint Version, bool Hidden = false, string? Formula = null);

/// <summary>One page of rows. The values are string, long, decimal, DateOnly, DateTime, bool or null. <see cref="Keys"/> name the rows of an own table. <see cref="Problem"/> is the key of the text that says why there are none.</summary>
public sealed record RowPage(IReadOnlyList<ColumnView> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows, IReadOnlyList<long> Keys, int Page, long Total, string? Problem = null);

/// <param name="Type">Null lets MatBi find it out with the next run.</param>
public sealed record ColumnForm(string? Name, ColumnType? Type, Notation Notation, uint Version, bool Hidden = false);

/// <summary>Tables, their rows and columns. Everybody who may see the workspace sees them, changing them takes the level to edit.</summary>
public sealed class TableService(MatBiDbContext db, WorkspaceService workspaces, IServiceProvider services)
{
    public const int PageSize = 50;

    /// <summary>The tables the person may know of. Who only looks gets the number of rows they may see, and no calculated table with foreign rows in it.</summary>
    public async Task<IReadOnlyList<TableView>> ListAsync(Person person, long workspace, CancellationToken cancel = default)
    {
        var level = (await workspaces.OpenAsync(person, workspace, WorkspaceLevel.View, cancel)).Level;
        var tables = await View(db.DataTables.Where(x => x.WorkspaceId == workspace), level).ToListAsync(cancel);
        return level >= WorkspaceLevel.Edit ? tables : await LimitAsync(person, workspace, level, tables, cancel);
    }

    public async Task<TableView> OpenAsync(Person person, long workspace, long id, WorkspaceLevel least = WorkspaceLevel.View, CancellationToken cancel = default)
    {
        var level = (await workspaces.OpenAsync(person, workspace, least, cancel)).Level;
        var table = await View(db.DataTables.Where(x => x.WorkspaceId == workspace && x.Id == id), level).SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
        return level >= WorkspaceLevel.Edit ? table : (await LimitAsync(person, workspace, level, [table], cancel)).SingleOrDefault() ?? throw new NotFoundException();
    }

    /// <summary>The columns. Who only looks does not see the hidden ones.</summary>
    public async Task<IReadOnlyList<ColumnView>> ColumnsAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        await OpenAsync(person, workspace, id, cancel: cancel);
        var model = await ModelAsync(person, workspace, cancel);
        return [.. Columns(model, model.Tables[id]).Select(x => View(model, x))];
    }

    /// <summary>A page of the rows the person may see, in the order they came in or sorted by a column.</summary>
    public async Task<RowPage> RowsAsync(Person person, long workspace, long id, int page, long? sortBy = null, bool descending = false, CancellationToken cancel = default)
    {
        await OpenAsync(person, workspace, id, cancel: cancel);
        try
        {
            return await QueryService.ReadAsync(db, () => ModelAsync(person, workspace, cancel), (model, connection) => ReadAsync(connection, model, id, page, sortBy, descending, cancel), cancel);
        }
        catch (RuleException ex) when (ex.Key is "Query.TooSlow" or "Query.Failed")
        {
            return new RowPage([], [], [], 1, 0, ex.Key == "Query.TooSlow" ? "Table.TooSlow" : ex.Key);
        }
    }

    public async Task SaveAsync(Person person, long workspace, long id, string? name, string? description, uint version, CancellationToken cancel = default)
    {
        var table = await FindAsync(person, workspace, id, cancel);
        db.Entry(table).Property(x => x.Version).OriginalValue = version;
        table.Version = version + 1;
        table.Name = AccountService.ReadName(name, most: Limits.Name);
        table.Description = AccountService.ReadText(description, "Description", Limits.Description);
        await ImportService.SaveTableNameAsync(db, "Name", cancel);
    }

    /// <summary>Deletes the table with its rows and the import that fills it.</summary>
    public async Task DeleteAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        var table = await FindAsync(person, workspace, id, cancel);
        var model = await ModelAsync(person, workspace, cancel);
        if ((model.UserOf(model.Tables[id]) ?? await Dashboards.DashboardService.UserOfAsync(db, workspace, [.. model.Tables[id].Columns.Select(x => x.Id)], [], cancel)) is { } user)
        {
            throw new RuleException("Rule.InUse", null, user);
        }

        if (model.RulesReaching(id).Count > 0)
        {
            await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Manage, cancel); // other tables may get their rights through this one
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        await TableRewriter.LockAsync(db, table, cancel);
        if (table.Physical is not null)
        {
            var (connection, inner) = TableRewriter.Connection(db);
            await TableStore.RunAsync(connection, "drop table if exists " + TableStore.Table(table.Physical), cancel, inner);
        }

        db.DataTables.Remove(table);
        await db.SaveAsync(cancel);
        await transaction.CommitAsync(cancel);
    }

    /// <summary>Name and type of a column. Another type changes the rows at once; when a value does not fit, nothing changes.</summary>
    public async Task SaveColumnAsync(Person person, long workspace, long id, long columnId, ColumnForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(form);
        var table = await FindAsync(person, workspace, id, cancel);
        await db.Entry(table).Collection(x => x.Columns).LoadAsync(cancel);
        var column = table.Columns.SingleOrDefault(x => x.Id == columnId) ?? throw new NotFoundException();
        db.Entry(column).Property(x => x.Version).OriginalValue = form.Version;
        db.Entry(column).Property(x => x.Name).IsModified = true; // so that a change by somebody else is noticed even when nothing changes here
        column.Name = ReadColumnName(form.Name, table, column);
        column.Hidden = form.Hidden;
        var before = column.Type;
        if (table.Kind is not TableKind.Calendar and not TableKind.Calculated && column.Formula is null)
        {
            column.Notation = Enum.IsDefined(form.Notation) ? form.Notation : throw new RuleException("Rule.Choose", "Notation");
            column.TypeFixed = form.Type is not null;
            column.Type = form.Type is not { } type ? before : Enum.IsDefined(type) ? type : throw new RuleException("Rule.Choose", "Type");
        }

        if (column.Type != before && table.Physical is not null)
        {
            await services.GetRequiredService<TableRewriter>().ChangeTypeAsync(table, column, cancel);
            return;
        }

        await db.SaveAsync(cancel);
    }

    /// <summary>Which of these other types every value of its column has. Only looks.</summary>
    internal async Task<IReadOnlyList<ColumnType?>> PossibleAsync(Person person, long workspace, long id, IReadOnlyList<(long Column, ColumnType Type, Notation Notation)> wanted, CancellationToken cancel)
    {
        var table = await FindAsync(person, workspace, id, cancel);
        var found = new List<ColumnType?>();
        await using var connection = new NpgsqlConnection(db.Database.GetConnectionString());
        await connection.OpenAsync(cancel);
        foreach (var (number, type, notation) in wanted)
        {
            var column = await db.DataColumns.AsNoTracking().SingleOrDefaultAsync(x => x.Id == number && x.DataTableId == id && x.Formula == null && !x.Missing, cancel);
            var fits = table is { Physical: not null, Kind: TableKind.Imported } && column is not null && column.Type != type;
            if (fits)
            {
                await using var command = new NpgsqlCommand($"select distinct {TableStore.Column(column!.Number)} from {TableStore.Table(table.Physical!)} where {TableStore.Column(column.Number)} is not null", connection) { CommandTimeout = 60 };
                await using var rows = await command.ExecuteReaderAsync(cancel);
                while (fits && await rows.ReadAsync(cancel))
                {
                    fits = Values.TryRead(rows.GetValue(0), type, notation, TimeZoneInfo.Utc, out _);
                }
            }

            found.Add(fits ? type : null);
        }

        return found;
    }

    internal static string ReadColumnName(string? name, DataTable table, DataColumn? column)
    {
        var read = AccountService.ReadName(name, most: Limits.ColumnName);
        return read.AsSpan().IndexOfAny('[', ']') >= 0 ? throw new RuleException("Rule.ColumnBrackets", "Name")
            : table.Columns.Any(x => x != column && x.Name.Equals(read, StringComparison.OrdinalIgnoreCase)) ? throw new RuleException("Rule.ColumnName", "Name") : read;
    }

    /// <summary>The name, or with a number behind it when a column is called that already.</summary>
    internal static string FreeName(string name, DataTable table) =>
        Enumerable.Range(1, table.Columns.Count + 1).Select(x => x == 1 ? name : $"{name} {x}").First(x => !table.Columns.Any(y => y.Name.Equals(x, StringComparison.OrdinalIgnoreCase)));

    internal async Task<DataTable> FindAsync(Person person, long workspace, long id, CancellationToken cancel)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        return await db.DataTables.SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == id, cancel) ?? throw new NotFoundException();
    }

    private static IQueryable<TableView> View(IQueryable<DataTable> query, WorkspaceLevel level, MatBiDbContext db)
    {
        var edit = level >= WorkspaceLevel.Edit;
        return query.AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Id).Select(x => new TableView(x.Id, x.Name, x.Description, x.Kind, x.Rows, x.Columns.Count, x.LoadedAt,
            edit ? db.Imports.Where(y => y.DataTableId == x.Id).Select(y => (long?)y.Id).FirstOrDefault() : null,
            db.ImportRuns.Any(y => y.Import!.DataTableId == x.Id && y.State == RunState.Running),
            db.ImportRuns.Where(y => y.Import!.DataTableId == x.Id).OrderByDescending(y => y.Id).Select(y => (RunState?)y.State).FirstOrDefault() == RunState.Failed,
            x.Calendar, x.Version));
    }

    private IQueryable<TableView> View(IQueryable<DataTable> query, WorkspaceLevel level) => View(query, level, db);

    private async Task<ModelSnapshot> ModelAsync(Person person, long workspace, CancellationToken cancel) =>
        await ModelSnapshot.LoadAsync(db, workspace, person, (await workspaces.OpenAsync(person, workspace, cancel: cancel)).Level, cancel);

    private static List<DataColumn> Columns(ModelSnapshot model, DataTable table) => [.. table.Columns.Where(x => model.SeesAll || !model.IsHidden(x)).OrderBy(x => x.Position).ThenBy(x => x.Id)];

    private static ColumnView View(ModelSnapshot model, DataColumn x) =>
        new(x.Id, x.Name, x.SourceName, x.Type, x.TypeFixed, x.Notation, x.Missing, x.Formula is not null, x.Version, model.IsHidden(x), model.SeesAll ? ModelService.Show(model, x.Formula, x.DataTableId) : null);

    /// <summary>Leaves out closed tables, and counts the rows of those with rights anew.</summary>
    private async Task<IReadOnlyList<TableView>> LimitAsync(Person person, long workspace, WorkspaceLevel level, List<TableView> tables, CancellationToken cancel) =>
        await QueryService.ReadAsync(db, () => ModelSnapshot.LoadAsync(db, workspace, person, level, cancel), async (model, connection) =>
        {
            var seen = new List<TableView>();
            foreach (var view in tables.Where(x => model.Tables.TryGetValue(x.Id, out var table) && model.IsOpen(table)))
            {
                var table = model.Tables[view.Id];
                seen.Add(view with { Rows = await CountAsync(connection, model, table, cancel), Columns = Columns(model, table).Count });
            }

            return seen;
        }, cancel);

    private static async Task<long> CountAsync(NpgsqlConnection connection, ModelSnapshot model, DataTable table, CancellationToken cancel)
    {
        var arguments = new Arguments();
        try
        {
            if (new RowRights(model, new FormulaSql(model, arguments), arguments).Condition(table, "f") is not { } rights)
            {
                return table.Rows;
            }

            await using var command = arguments.Command($"select count(*) from {(table.Physical is null ? "(select 1 where false)" : TableStore.Table(table.Physical))} f where {rights}", connection, null);
            return table.Physical is null ? 0 : (long)(await command.ExecuteScalarAsync(cancel))!;
        }
        catch (RuleException)
        {
            return 0; // a rule that cannot be applied shows nothing
        }
    }

    private static async Task<RowPage> ReadAsync(NpgsqlConnection connection, ModelSnapshot model, long id, int page, long? sortBy, bool descending, CancellationToken cancel)
    {
        var table = model.Tables.GetValueOrDefault(id) ?? throw new NotFoundException();
        var columns = Columns(model, table);
        var views = columns.Select(x => View(model, x)).ToList();
        if (table.Physical is null)
        {
            return new RowPage(views, [], [], 1, 0);
        }

        var arguments = new Arguments();
        var formulas = new FormulaSql(model, arguments);
        var (own, pieces) = (table.Kind == TableKind.Own, new List<Piece>());
        foreach (var column in columns)
        {
            try
            {
                var piece = formulas.Column(column, "f");
                pieces.Add(column.Formula is not null && piece.IsNumber ? piece with { Sql = $"trim_scale(round({piece.Sql}, 10))" } : piece);
            }
            catch (RuleException)
            {
                pieces.Add(new Piece("null::text", ColumnType.Text)); // the formula no longer fits; its own page says why
            }
        }

        string? rights;
        try
        {
            rights = new RowRights(model, formulas, arguments).Condition(table, "f");
        }
        catch (RuleException ex) when (ex.Key == "Query.Rights")
        {
            return new RowPage(views, [], [], 1, 0, ex.Key);
        }

        var total = await CountAsync(connection, model, table, cancel);
        page = Math.Clamp(page, 1, (int)Math.Max(1, (total + PageSize - 1) / PageSize));
        var sorted = columns.FindIndex(x => x.Id == sortBy);
        var order = sorted < 0 ? "" : $"{sorted + 2} {(descending ? "desc" : "asc")} nulls last, ";
        var names = string.Join(", ", pieces.Select(x => x.Sql).Prepend(own ? "f.id" : "0::bigint"));
        var skip = arguments.Add((long)(page - 1) * PageSize, "bigint");
        await using var command = arguments.Command($"select {names} from {TableStore.Table(table.Physical)} f{(rights is null ? "" : " where " + rights)} order by {order}{(own ? "f.id" : "f.ctid")} limit {PageSize} offset {skip}", connection, null);
        await using var reader = await command.ExecuteReaderAsync(cancel);
        var (rows, keys) = (new List<IReadOnlyList<object?>>(), new List<long>());
        while (await reader.ReadAsync(cancel))
        {
            keys.Add(reader.GetInt64(0));
            var row = new object?[columns.Count];
            for (var i = 0; i < row.Length; i++)
            {
                row[i] = await reader.IsDBNullAsync(i + 1, cancel) ? null : pieces[i].Type == ColumnType.Date ? reader.GetFieldValue<DateOnly>(i + 1) : reader.GetValue(i + 1);
            }

            rows.Add(row);
        }

        return new RowPage(views, rows, own ? keys : [], page, total);
    }
}
