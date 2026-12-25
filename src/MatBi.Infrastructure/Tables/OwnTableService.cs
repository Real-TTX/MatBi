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
using Npgsql;

namespace MatBi.Infrastructure.Tables;

/// <param name="Values">By the id of the column.</param>
/// <param name="Version">Changes with every change of the row.</param>
public sealed record OwnRow(IReadOnlyDictionary<long, object?> Values, string Version);

/// <summary>Tables filled by hand: their columns and rows. The rows have a number (<c>id</c>) in the physical table.</summary>
public sealed class OwnTableService(MatBiDbContext db, WorkspaceService workspaces, TableService tables, TimeProvider time)
{
    public async Task<long> CreateAsync(Person person, long workspace, string? name, string? description, CancellationToken cancel = default)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        var table = new DataTable
        {
            WorkspaceId = workspace, Kind = TableKind.Own, LoadedAt = time.GetUtcNow().UtcDateTime,
            Name = AccountService.ReadName(name, most: Limits.Name), Description = AccountService.ReadText(description, "Description", Limits.Description),
        };
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        db.DataTables.Add(table);
        await ImportService.SaveTableNameAsync(db, "Name", cancel);
        table.Physical = TableStore.NewName(table.Id);
        var (connection, inner) = TableRewriter.Connection(db);
        await TableStore.CreateAsync(connection, table.Physical, [], cancel, true, inner);
        await db.SaveAsync(cancel);
        await transaction.CommitAsync(cancel);
        return table.Id;
    }

    public async Task AddColumnAsync(Person person, long workspace, long id, ColumnForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(form);
        var table = await FindAsync(person, workspace, id, cancel);
        await using var transaction = await LockAsync(table, cancel);
        var column = new DataColumn
        {
            DataTableId = id, Name = TableService.ReadColumnName(form.Name, table, null), TypeFixed = true,
            Type = form.Type is { } type && Enum.IsDefined(type) ? type : throw new RuleException("Rule.Choose", "Type"),
            Notation = Enum.IsDefined(form.Notation) ? form.Notation : throw new RuleException("Rule.Choose", "Notation"),
            Number = table.Columns.Select(x => x.Number).DefaultIfEmpty().Max() + 1, Position = table.Columns.Select(x => x.Position).DefaultIfEmpty().Max() + 1,
        };
        if (table.Columns.Count >= Limits.Columns)
        {
            throw new RuleException("Rule.TooManyColumns", null, Limits.Columns);
        }

        await RunAsync($"alter table {TableStore.Table(table.Physical!)} add column {TableStore.Column(column.Number)} {TableStore.SqlType(column.Type)}", cancel);
        db.DataColumns.Add(column);
        await db.SaveAsync(cancel);
        await transaction.CommitAsync(cancel);
    }

    /// <summary>Deletes a column with its values: of an own table, or one that an import no longer finds.</summary>
    public async Task DeleteColumnAsync(Person person, long workspace, long id, long columnId, CancellationToken cancel = default)
    {
        var table = await tables.FindAsync(person, workspace, id, cancel);
        await using var transaction = await LockAsync(table, cancel);
        var column = table.Columns.SingleOrDefault(x => x.Id == columnId) ?? throw new NotFoundException();
        if (table.Kind != TableKind.Own && !column.Missing && column.Formula is null)
        {
            throw new RuleException("Rule.ColumnFromSource");
        }

        var model = await ModelSnapshot.LoadAsync(db, workspace, person, WorkspaceLevel.Edit, cancel);
        if ((model.UserOf(model.Columns[columnId]) ?? await Dashboards.DashboardService.UserOfAsync(db, workspace, [columnId], [], cancel)) is { } user)
        {
            throw new RuleException("Rule.InUse", null, user);
        }

        if (table.Physical is not null && column.Formula is null)
        {
            await RunAsync($"alter table {TableStore.Table(table.Physical)} drop column if exists {TableStore.Column(column.Number)}", cancel);
        }

        db.DataColumns.Remove(column);
        await db.SaveAsync(cancel);
        await transaction.CommitAsync(cancel);
    }

    public async Task<OwnRow> OpenRowAsync(Person person, long workspace, long id, long row, CancellationToken cancel = default)
    {
        var table = await FindAsync(person, workspace, id, cancel);
        var columns = await db.DataColumns.AsNoTracking().Where(x => x.DataTableId == id && x.Formula == null).ToListAsync(cancel);
        await using var connection = new NpgsqlConnection(db.Database.GetConnectionString());
        await connection.OpenAsync(cancel);
        await using var command = new NpgsqlCommand($"select {string.Join(", ", columns.Select(x => TableStore.Column(x.Number)).Prepend("xmin::text"))} from {TableStore.Table(table.Physical!)} where id = $1", connection);
        command.Parameters.Add(new NpgsqlParameter { Value = row });
        await using var reader = await command.ExecuteReaderAsync(cancel);
        if (!await reader.ReadAsync(cancel))
        {
            throw new NotFoundException();
        }

        var values = new Dictionary<long, object?>();
        for (var i = 0; i < columns.Count; i++)
        {
            values[columns[i].Id] = await reader.IsDBNullAsync(i + 1, cancel) ? null : columns[i].Type == ColumnType.Date ? reader.GetFieldValue<DateOnly>(i + 1) : reader.GetValue(i + 1);
        }

        return new OwnRow(values, reader.GetString(0));
    }

    /// <summary>Writes a row, or a new one with <paramref name="row"/> 0.</summary>
    /// <param name="texts">What the person typed, by the id of the column.</param>
    /// <param name="notation">How the person writes numbers and days, where the column does not say it.</param>
    public async Task SaveRowAsync(Person person, long workspace, long id, long row, IReadOnlyDictionary<long, string?> texts, Notation notation, string? version, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(texts);
        var table = await FindAsync(person, workspace, id, cancel);
        await using var transaction = await LockAsync(table, cancel);
        var columns = table.Columns.Where(x => x.Formula is null).OrderBy(x => x.Position).ToList();
        if (columns.Count == 0)
        {
            throw new RuleException("Rule.NoColumns");
        }

        var values = columns.Select(x => Read(x, texts.GetValueOrDefault(x.Id), notation)).ToList();
        if (values.TrueForAll(x => x is null))
        {
            throw new RuleException("Rule.EmptyRow");
        }

        var (names, name) = (columns.Select(x => TableStore.Column(x.Number)).ToList(), TableStore.Table(table.Physical!));
        await using var command = new NpgsqlCommand { Connection = TableRewriter.Connection(db).Connection, Transaction = TableRewriter.Connection(db).Transaction };
        for (var i = 0; i < values.Count; i++)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = values[i] ?? DBNull.Value, DataTypeName = TableStore.SqlType(columns[i].Type) });
        }

        if (row == 0)
        {
            command.CommandText = $"insert into {name} ({string.Join(", ", names)}) values ({string.Join(", ", names.Select((_, i) => $"${i + 1}"))})";
        }
        else
        {
            command.CommandText = $"update {name} set {string.Join(", ", names.Select((x, i) => $"{x} = ${i + 1}"))} where id = ${names.Count + 1} and xmin::text = ${names.Count + 2}";
            command.Parameters.Add(new NpgsqlParameter { Value = row });
            command.Parameters.Add(new NpgsqlParameter { Value = version ?? "" });
        }

        if (await command.ExecuteNonQueryAsync(cancel) == 0)
        {
            throw new ConflictException();
        }

        await CountAsync(id, row == 0 ? 1 : 0, cancel);
        await transaction.CommitAsync(cancel);
    }

    public async Task DeleteRowAsync(Person person, long workspace, long id, long row, CancellationToken cancel = default)
    {
        var table = await FindAsync(person, workspace, id, cancel);
        await using var transaction = await LockAsync(table, cancel);
        await using var command = new NpgsqlCommand($"delete from {TableStore.Table(table.Physical!)} where id = $1", TableRewriter.Connection(db).Connection, TableRewriter.Connection(db).Transaction);
        command.Parameters.Add(new NpgsqlParameter { Value = row });
        if (await command.ExecuteNonQueryAsync(cancel) == 0)
        {
            throw new NotFoundException();
        }

        await CountAsync(id, -1, cancel);
        await transaction.CommitAsync(cancel);
    }

    /// <summary>A calendar with one row a day, new or with other years or another state. The names people gave its columns stay.</summary>
    public async Task<long> SaveCalendarAsync(Person person, long workspace, long id, CalendarForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(form);
        var table = id == 0 ? null : await tables.FindAsync(person, workspace, id, cancel);
        if (table is null)
        {
            await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        }
        else if (table.Kind != TableKind.Calendar)
        {
            throw new NotFoundException();
        }

        var name = AccountService.ReadName(form.Name, most: Limits.Name);
        var description = AccountService.ReadText(form.Description, "Description", Limits.Description);
        var from = form.FromYear is >= Holidays.FirstYear and <= Holidays.LastYear ? form.FromYear.Value : throw new RuleException("Rule.Years", "FromYear", Holidays.FirstYear, Holidays.LastYear);
        var to = form.ToYear is { } last && last >= from && last <= Holidays.LastYear ? last : throw new RuleException("Rule.Years", "ToYear", from, Holidays.LastYear);
        var state = Holidays.States.Contains(form.State ?? "") ? form.State ?? "" : throw new RuleException("Rule.Choose", "State");
        var more = (form.More ?? []).Where(x => x != (state.Length == 0 ? "DE" : state)).Distinct().Order(StringComparer.Ordinal).ToList();
        if (more.Exists(x => x.Length == 0 || !Holidays.States.Contains(x == "DE" ? "" : x)))
        {
            throw new RuleException("Rule.Choose", "More");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        if (table is null)
        {
            table = new DataTable { WorkspaceId = workspace, Kind = TableKind.Calendar, Name = name, Description = description };
            db.DataTables.Add(table);
        }
        else
        {
            await TableRewriter.LockAsync(db, table, cancel);
            await db.Entry(table).Collection(x => x.Columns).LoadAsync(cancel);
            db.Entry(table).Property(x => x.Version).OriginalValue = form.Version;
            table.Version = form.Version + 1;
            (table.Name, table.Description) = (name, description);
        }

        var before = table.Calendar;
        table.Calendar = new CalendarSettings(from, to, state, before?.Language ?? Languages.Read(form.Language), string.Join(',', more));
        await ImportService.SaveTableNameAsync(db, "Name", cancel);
        if (table.Calendar != before)
        {
            await DropStatesAsync(person, table, more, cancel);
            await FillAsync(table, table.Calendar, cancel);
        }

        await transaction.CommitAsync(cancel);
        return table.Id;
    }

    /// <summary>The columns of states that are no longer chosen go, unless something is made of them.</summary>
    private async Task DropStatesAsync(Person person, DataTable table, List<string> more, CancellationToken cancel)
    {
        var gone = table.Columns.Where(x => x.Formula is null && x.SourceName?.Split(':') is [_, var state] && !more.Contains(state)).ToList();
        if (gone.Count == 0)
        {
            return;
        }

        var model = await ModelSnapshot.LoadAsync(db, table.WorkspaceId, person, WorkspaceLevel.Edit, cancel);
        if ((gone.Select(x => model.UserOf(model.Columns[x.Id])).FirstOrDefault(x => x is not null) ?? await Dashboards.DashboardService.UserOfAsync(db, table.WorkspaceId, [.. gone.Select(x => x.Id)], [], cancel)) is { } user)
        {
            throw new RuleException("Rule.InUse", "More", user);
        }

        db.DataColumns.RemoveRange(gone);
        await db.SaveAsync(cancel);
    }

    private async Task FillAsync(DataTable table, CalendarSettings settings, CancellationToken cancel)
    {
        var parts = CalendarRows.Of(settings.Others());
        foreach (var part in parts.Where(x => table.Columns.All(y => y.SourceName != x.Key)))
        {
            var (number, position) = (table.Columns.Select(x => x.Number).DefaultIfEmpty().Max() + 1, table.Columns.Select(x => x.Position).DefaultIfEmpty().Max() + 1);
            table.Columns.Add(new DataColumn { SourceName = part.Key, Name = TableService.FreeName(CalendarRows.NameOf(part.Key, settings.Language), table), Type = part.Type, TypeFixed = true, Number = number, Position = position });
        }

        var (connection, inner) = TableRewriter.Connection(db);
        var (old, fresh) = (table.Physical, TableStore.NewName(table.Id));
        await TableStore.CreateAsync(connection, fresh, parts.Select(x => (table.Columns.Single(y => y.SourceName == x.Key).Number, x.Type)), cancel, transaction: inner);
        table.Rows = 0;
        await using (var copy = await connection.BeginBinaryImportAsync($"copy {TableStore.Table(fresh)} from stdin (format binary)", cancel))
        {
            foreach (var row in CalendarRows.Of(settings))
            {
                await copy.StartRowAsync(cancel);
                for (var i = 0; i < row.Length; i++)
                {
                    await TableStore.WriteAsync(copy, row[i], parts[i].Type, cancel);
                }

                table.Rows++;
            }

            await copy.CompleteAsync(cancel);
        }

        if (old is not null)
        {
            await TableStore.RunAsync(connection, "drop table if exists " + TableStore.Table(old), cancel, inner);
        }

        (table.Physical, table.LoadedAt) = (fresh, time.GetUtcNow().UtcDateTime);
        await db.SaveAsync(cancel);
        await ModelChecks.AfterChangeAsync(db, table.Id, cancel);
    }

    private static object? Read(DataColumn column, string? text, Notation notation) =>
        Values.TryRead(string.IsNullOrWhiteSpace(text) ? null : text.Trim(), column.Type, column.Notation == Notation.Automatic ? notation : column.Notation, TimeZoneInfo.Utc, out var value)
            ? value
            : throw new RuleException(column.Type switch { ColumnType.Whole => "Rule.Value.Whole", ColumnType.Decimal => "Rule.Value.Decimal", ColumnType.Date => "Rule.Value.Date", ColumnType.DateTime => "Rule.Value.DateTime", _ => "Rule.Choose" }, "v" + column.Id);

    private async Task<DataTable> FindAsync(Person person, long workspace, long id, CancellationToken cancel) =>
        await tables.FindAsync(person, workspace, id, cancel) is { Kind: TableKind.Own } table ? table : throw new NotFoundException();

    /// <summary>One change of a table at a time. The columns are read behind the lock.</summary>
    private async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> LockAsync(DataTable table, CancellationToken cancel)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancel);
        try
        {
            await TableRewriter.LockAsync(db, table, cancel);
            await db.Entry(table).Collection(x => x.Columns).LoadAsync(cancel);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    private async Task CountAsync(long id, int more, CancellationToken cancel)
    {
        await db.DataTables.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(y => y.Rows, y => y.Rows + more).SetProperty(y => y.LoadedAt, time.GetUtcNow().UtcDateTime), cancel);
        await ModelChecks.AfterChangeAsync(db, id, cancel);
    }

    private Task RunAsync(string sql, CancellationToken cancel) => TableStore.RunAsync(TableRewriter.Connection(db).Connection, sql, cancel, TableRewriter.Connection(db).Transaction);
}

/// <param name="Language">For the names of columns, months, weekdays and holidays of a new calendar.</param>
/// <param name="More">Further states with columns of their own, <c>DE</c> for the days that are free everywhere.</param>
public sealed record CalendarForm(string? Name, string? Description, int? FromYear, int? ToYear, string? State, string? Language, uint Version, IReadOnlyList<string>? More = null);
