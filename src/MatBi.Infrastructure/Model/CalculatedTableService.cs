using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Imports;
using MatBi.Infrastructure.Loading;
using MatBi.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatBi.Infrastructure.Model;

public sealed record CalculatedForm(string? Name, string? Description, DataQuery Query, uint Version);

/// <param name="Restricted">The tables with rights on rows it is made of.</param>
/// <param name="Released">Those who only look may see it although it is made of such tables.</param>
public sealed record CalculatedView(long Id, string Name, string? Description, DataQuery Query, bool Stale, string? Problem, IReadOnlyList<string> ProblemValues, IReadOnlyList<string> Restricted, bool Released, uint Version);

/// <summary>Tables that are the result of a query. MatBi calculates them over all rows; that is why those who only look see them only when nothing with rights is in them, or after a release.</summary>
public sealed class CalculatedTableService(MatBiDbContext db, WorkspaceService workspaces, ModelService models, QueryService queries, TimeProvider clock, ILogger<CalculatedTableService> log)
{
    public const int MostRows = 1_000_000;

    public async Task<CalculatedView> OpenAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        var model = await models.EditAsync(person, workspace, cancel);
        var table = model.Tables.GetValueOrDefault(id) is { Kind: TableKind.Calculated } found ? found : throw new NotFoundException();
        var restricted = model.RestrictedSources(table);
        return new CalculatedView(table.Id, table.Name, table.Description, table.Query!, table.Stale, table.Problem, table.ProblemValues,
            [.. restricted.Select(x => model.Tables[x].Name).Order(StringComparer.CurrentCultureIgnoreCase)], restricted.All(table.ReleasedFor.Contains), table.Version);
    }

    /// <summary>Saves the query and calculates the table at once.</summary>
    /// <param name="id">0 for a new one.</param>
    public async Task<long> SaveAsync(Person person, long workspace, long id, CalculatedForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(form);
        var model = await models.EditAsync(person, workspace, cancel);
        var query = form.Query with { Limit = 0, Total = false, Sort = null };
        QueryService.Check(model, query);
        if (id != 0 && DependsOn(model, query, id))
        {
            throw new RuleException("Join.Circle", "Query");
        }

        var table = id == 0 ? new DataTable { WorkspaceId = workspace, Kind = TableKind.Calculated }
            : await db.DataTables.Include(x => x.Columns).SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == id && x.Kind == TableKind.Calculated, cancel) ?? throw new NotFoundException();
        if (id == 0)
        {
            db.DataTables.Add(table);
        }
        else
        {
            db.Entry(table).Property(x => x.Version).OriginalValue = form.Version;
        }

        (table.Name, table.Description) = (AccountService.ReadName(form.Name, most: Limits.Name), AccountService.ReadText(form.Description, "Description", Limits.Description));
        (table.Query, table.Stale, table.ReleasedFor, table.Version) = (query, true, [], form.Version + 1);
        var names = Names(query);
        if (await Dashboards.DashboardService.UserOfAsync(db, workspace, [.. table.Columns.Where(x => x.Formula is null && !names.Contains(x.SourceName)).Select(x => x.Id)], [], cancel) is { } user)
        {
            throw new RuleException("Rule.InUse", "Query", user);
        }

        Columns(model, table, query, person.Language);
        await ImportService.SaveTableNameAsync(db, "Name", cancel);
        await RefreshAsync(table.Id, cancel);
        return table.Id;
    }

    public async Task RefreshNowAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        await OpenAsync(person, workspace, id, cancel);
        await RefreshAsync(id, cancel);
    }

    /// <summary>Lets everybody who sees the workspace see the table, although it is made of rows with rights, or takes that back.</summary>
    public async Task ReleaseAsync(Person person, long workspace, long id, bool release, CancellationToken cancel = default)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Manage, cancel);
        var model = await models.EditAsync(person, workspace, cancel);
        var table = await db.DataTables.SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == id && x.Kind == TableKind.Calculated, cancel) ?? throw new NotFoundException();
        table.ReleasedFor = release ? [.. model.RestrictedSources(model.Tables[id])] : [];
        await db.SaveAsync(cancel);
    }

    /// <summary>Calculates every table whose rows are out of date, first those the others are made of.</summary>
    internal async Task RefreshDueAsync(CancellationToken cancel)
    {
        for (var round = 0; round < 50; round++)
        {
            var due = await db.DataTables.AsNoTracking().Where(x => x.Kind == TableKind.Calculated && x.Stale).OrderBy(x => x.Id).Select(x => new { x.Id, x.WorkspaceId }).ToListAsync(cancel);
            if (due.Count == 0)
            {
                return;
            }

            var model = await ModelSnapshot.LoadAsync(db, due[0].WorkspaceId, null, WorkspaceLevel.Manage, cancel);
            var here = due.Where(x => x.WorkspaceId == due[0].WorkspaceId).Select(x => x.Id).ToHashSet();
            await RefreshAsync(here.FirstOrDefault(x => model.Tables.TryGetValue(x, out var table) && !model.TablesRead(table.Query!).Any(y => y != x && here.Contains(y)), due[0].Id), cancel);
        }
    }

    /// <summary>Marks the tables whose period moves with the day.</summary>
    internal async Task NewDayAsync(CancellationToken cancel)
    {
        var moving = (await db.DataTables.AsNoTracking().Where(x => x.Kind == TableKind.Calculated).Select(x => new { x.Id, x.Query }).ToListAsync(cancel))
            .Where(x => x.Query is { } query && (query.Compare != Compare.None || query.Period is { Kind: not PeriodKind.Between })).Select(x => x.Id).ToList();
        await db.DataTables.Where(x => moving.Contains(x.Id)).ExecuteUpdateAsync(x => x.SetProperty(y => y.Stale, true), cancel);
    }

    /// <summary>Calculates one table. When it does not work, the old rows stay and the page says why.</summary>
    private async Task RefreshAsync(long id, CancellationToken cancel)
    {
        RuleException? problem;
        try
        {
            await CalculateAsync(id, cancel);
            return;
        }
        catch (RuleException ex)
        {
            problem = ex;
        }
        catch (PostgresException ex)
        {
            log.LogWarning("A calculated table failed: {State}", ex.SqlState);
            problem = new RuleException(ex.SqlState == PostgresErrorCodes.QueryCanceled ? "Query.TooSlow" : "Query.Failed");
        }

        db.ChangeTracker.Clear();
        if (await db.DataTables.SingleOrDefaultAsync(x => x.Id == id, cancel) is { } table)
        {
            (table.Stale, table.Problem, table.ProblemValues) = (false, problem.Key, [.. problem.Values.Select(x => Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture) ?? "")]);
            await db.SaveAsync(cancel);
        }
    }

    private async Task CalculateAsync(long id, CancellationToken cancel)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        await db.Database.ExecuteSqlAsync($"set local lock_timeout = '20s'", cancel);
        await db.Database.ExecuteSqlAsync($"select 1 from \"DataTable\" where \"Id\" = {id} for update", cancel);
        var table = await db.DataTables.Include(x => x.Columns).SingleOrDefaultAsync(x => x.Id == id && x.Kind == TableKind.Calculated, cancel);
        if (table is null)
        {
            return;
        }

        var model = await ModelSnapshot.LoadAsync(db, table.WorkspaceId, null, WorkspaceLevel.Manage, cancel);
        var (connection, inner) = TableRewriter.Connection(db);
        await TableStore.RunAsync(connection, "set local statement_timeout = '55s'", cancel, inner); // an import waits for the tables read here, up to a minute
        var built = await queries.BuildAsync(connection, model, table.Query!, MostRows + 1, cancel);
        var names = Names(table.Query!);
        var types = built.Dimensions.Concat(built.Measures).Concat(built.Compared ? built.Measures : []).ToList();
        var columns = names.Select(x => table.Columns.Single(y => y.SourceName == x)).ToList();
        foreach (var (column, type) in columns.Zip(types))
        {
            column.Type = type;
        }

        var fresh = TableStore.NewName(id);
        await TableStore.CreateAsync(connection, fresh, columns.Select(x => (x.Number, x.Type)), cancel, transaction: inner);
        await using (var command = built.Arguments.Command($"insert into {TableStore.Table(fresh)} ({string.Join(", ", columns.Select(x => TableStore.Column(x.Number)))}) {built.Sql}", connection, inner))
        {
            table.Rows = await command.ExecuteNonQueryAsync(cancel);
        }

        if (table.Rows > MostRows)
        {
            throw new RuleException("Query.TooManyRows", null, MostRows);
        }

        if (table.Physical is not null)
        {
            await TableStore.RunAsync(connection, "drop table if exists " + TableStore.Table(table.Physical), cancel, inner);
        }

        (table.Physical, table.LoadedAt, table.Stale, table.Problem, table.ProblemValues) = (fresh, clock.GetUtcNow().UtcDateTime, false, null, []);
        await db.SaveAsync(cancel);
        await ModelChecks.AfterChangeAsync(db, id, cancel);
        await transaction.CommitAsync(cancel);
    }

    private static List<string> Names(DataQuery query) => [.. query.Dimensions.Select(CalculatedColumns.Dimension), .. query.Measures.Select(CalculatedColumns.Measure),
        .. query.Compare == Compare.None ? [] : query.Measures.Select(CalculatedColumns.Compared)];

    /// <summary>One column for each dimension and measure. Those that stay keep their name and number; what goes must not be in use.</summary>
    private static void Columns(ModelSnapshot model, DataTable table, DataQuery query, string language)
    {
        var names = Names(query);
        if (names.Distinct().Count() < names.Count)
        {
            throw new RuleException("Query.Twice", "Query");
        }

        foreach (var gone in table.Columns.Where(x => x.Formula is null && !names.Contains(x.SourceName)).ToList())
        {
            if (model.UserOf(model.Columns[gone.Id]) is { } user)
            {
                throw new RuleException("Rule.InUse", "Query", user);
            }

            table.Columns.Remove(gone);
        }

        var number = table.Columns.Select(x => x.Number).DefaultIfEmpty().Max();
        for (var i = 0; i < names.Count; i++)
        {
            if (table.Columns.FirstOrDefault(x => x.SourceName == names[i]) is { } there)
            {
                there.Position = i + 1;
                continue;
            }

            var measure = i - query.Dimensions.Count;
            var wanted = measure < 0 ? model.Columns[query.Dimensions[i].Column].Name + (query.Dimensions[i].Grain == TimeGranularity.None ? "" : $" ({TextCatalog.Get(language, "Grain." + query.Dimensions[i].Grain)})")
                : measure < query.Measures.Count ? model.Measures[query.Measures[measure]].Name
                : $"{model.Measures[query.Measures[measure - query.Measures.Count]].Name} ({TextCatalog.Get(language, "Compare." + query.Compare)})";
            var name = wanted;
            for (var again = 2; table.Columns.Any(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); again++)
            {
                name = $"{wanted} {again}";
            }

            table.Columns.Add(new DataColumn { SourceName = names[i], Name = name, Type = measure < 0 ? ColumnType.Text : ColumnType.Decimal, TypeFixed = true, Number = ++number, Position = i + 1 });
        }
    }

    private static bool DependsOn(ModelSnapshot model, DataQuery query, long id)
    {
        var (seen, next) = (new HashSet<long>(), new Queue<long>(model.TablesRead(query)));
        while (next.TryDequeue(out var current))
        {
            if (current == id)
            {
                return true;
            }

            if (seen.Add(current) && model.Tables[current].Query is { } inner)
            {
                foreach (var table in model.TablesRead(inner))
                {
                    next.Enqueue(table);
                }
            }
        }

        return false;
    }
}

/// <summary>Keeps the calculated tables up to date in the background.</summary>
internal sealed class CalculationWorker(IServiceScopeFactory scopes, ILogger<CalculationWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var day = default(DateOnly);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var tables = scope.ServiceProvider.GetRequiredService<CalculatedTableService>();
                if (scope.ServiceProvider.GetRequiredService<QueryService>().Today is var today && today != day)
                {
                    await tables.NewDayAsync(stoppingToken);
                    day = today;
                }

                await tables.RefreshDueAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning("Calculating the tables stopped for a moment: {Type}", ex.GetType().Name);
            }
        }
    }
}
