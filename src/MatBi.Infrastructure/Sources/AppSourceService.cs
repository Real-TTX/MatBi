using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Imports;
using MatBi.Infrastructure.Loading;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Workspaces;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Infrastructure.Sources;

/// <summary>An approval that is asked for, as the page shows it.</summary>
/// <param name="Ticket">Sealed: only the services can read it, and only for the person who asked.</param>
/// <param name="Url">The page of the other app where somebody approves.</param>
/// <param name="Interval">Seconds between two looks.</param>
public sealed record AppRequest(string Ticket, string AppName, string Code, string Url, int Interval);

public enum AppApproval
{
    Waiting,
    Connected,
    Denied,
    Gone,
}

/// <summary>What a connected app offers, and what of it is here already.</summary>
/// <param name="Busy">Rows are being loaded for the first time.</param>
public sealed record AppOffer(string AppName, string Address, string? Account, IReadOnlyList<OfferedTable> Tables, IReadOnlyList<OfferedPart> Relationships, IReadOnlyList<OfferedPart> Measures, IReadOnlyList<OfferedPart> Dashboards, bool Busy)
{
    /// <summary>Something that can be taken over now.</summary>
    public IEnumerable<OfferedPart> Ready => Relationships.Concat(Measures).Concat(Dashboards).Where(x => x is { There: false, Possible: true });
}

/// <param name="Import">0 while nobody has taken it.</param>
/// <param name="Last">How the last run went.</param>
public sealed record OfferedTable(string Name, string Label, string? Description, int Columns, long Import, long Table, bool Loaded, RunView? Last);

/// <param name="Possible">Every table it needs is loaded.</param>
public sealed record OfferedPart(string Id, string Label, string Sub, bool There, bool Possible);

/// <param name="Problems">What did not work, one sentence each.</param>
/// <param name="Dashboard">The dashboard that was made.</param>
public sealed record AppAdopted(int Made, IReadOnlyList<string> Problems, long? Dashboard);

/// <summary>
/// Another Mat app as a source (docs/DATA-CONTRACT.md): it is asked for approval, somebody gives it over there, and what the app offers is shown here. Tables, relationships, measures
/// and dashboards come in only when a person ticks them, through the same services as everything a person makes by hand.
/// </summary>
public sealed class AppSourceService(MatBiDbContext db, WorkspaceService workspaces, ImportService imports, ModelService models, DashboardService dashboards, IDataProtectionProvider protection, IServiceProvider services)
{
    private readonly MatAppClient _apps = services.GetRequiredService<MatAppClient>();
    private readonly SourceOpener _opener = services.GetRequiredService<SourceOpener>();
    private readonly ImportWorker _worker = services.GetRequiredService<ImportWorker>();
    private readonly ITimeLimitedDataProtector _seal = protection.CreateProtector("MatBi.AppRequest").ToTimeLimitedDataProtector();

    private sealed record Ticket(long Person, long Workspace, long Source, string Address, string App, string Name, string Code, string Language);

    /// <summary>Asks the app at an address for approval.</summary>
    /// <param name="source">Renews this source. 0 for a new one; when the workspace has one with the same address it is renewed.</param>
    /// <param name="here">How this MatBi is called over there, its host.</param>
    public async Task<AppRequest> AskAsync(Person person, long workspace, long source, string? address, string here, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        var place = await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        address = source == 0 ? MatAppClient.Address(address) : (await FindAsync(workspace, source, cancel)).Settings.Url!;
        if (source == 0)
        {
            source = (await db.DataSources.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.Kind == SourceKind.App).ToListAsync(cancel)).Find(x => string.Equals(x.Settings.Url, address, StringComparison.OrdinalIgnoreCase))?.Id ?? 0;
        }

        return await TryAsync(async limit =>
        {
            var at = new AppPlace(address, new Uri(address).Host, null, person.Language);
            var app = await _apps.InfoAsync(at, limit);
            // the name is the connection: approving the same name again replaces it, so it has to differ from workspace to workspace, also when the end is cut off
            var start = await _apps.StartAsync(at with { Name = app.Name! }, FormattableString.Invariant($"{here} #{workspace} · {place.Name}"), limit);
            var ticket = new Ticket(person.Id, workspace, source, address, app.Id!, app.Name!, start.DeviceCode, person.Language);
            return new AppRequest(_seal.Protect(JsonSerializer.Serialize(ticket), TimeSpan.FromSeconds(start.ExpiresIn)), app.Name!, start.UserCode, start.VerificationUrl, start.Interval);
        }, cancel);
    }

    /// <summary>Looks whether somebody has approved. Then the source is made, or the one it renews gets the new token.</summary>
    /// <returns>The number of the source once it is connected.</returns>
    public async Task<(AppApproval State, long Source)> ConnectAsync(Person person, long workspace, string? sealedTicket, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        if (Open(sealedTicket) is not { } ticket || ticket.Person != person.Id || ticket.Workspace != workspace)
        {
            return (AppApproval.Gone, 0);
        }

        var place = new AppPlace(ticket.Address, ticket.Name, null, ticket.Language);
        var (state, token) = await TryAsync(limit => _apps.PollAsync(place, ticket.Code, limit), cancel);
        if (state != ApprovalState.Granted)
        {
            return (state switch { ApprovalState.Waiting => AppApproval.Waiting, ApprovalState.Denied => AppApproval.Denied, _ => AppApproval.Gone }, 0);
        }

        var source = ticket.Source == 0 ? null : await db.DataSources.SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == ticket.Source, cancel);
        if (source is null)
        {
            db.DataSources.Add(source = new DataSource { WorkspaceId = workspace, Kind = SourceKind.App, Name = ticket.Name });
        }

        else
        {
            await LeaveAsync(services, source, cancel); // the old approval is not needed any more
        }

        source.Settings = new SourceSettings { Url = ticket.Address, App = ticket.App, AppName = ticket.Name, Account = Short(token!.AccountName), Language = source.Settings.Language ?? ticket.Language };
        source.ProtectedSecret = _opener.Protect(token.Token);
        await db.SaveAsync(cancel);
        return (AppApproval.Connected, source.Id);
    }

    public async Task<AppOffer> OfferAsync(Person person, long workspace, long source, CancellationToken cancel = default)
    {
        var (_, schema, here) = await LookAsync(person, workspace, source, cancel);
        var row = await FindAsync(workspace, source, cancel);
        var known = (await models.CatalogAsync(person, workspace, cancel)).Measures.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = await db.Dashboards.Where(x => x.WorkspaceId == workspace).Select(x => x.Name).ToListAsync(cancel);
        var made = await db.Measures.Where(x => x.WorkspaceId == workspace && x.Origin != null).Select(x => x.Origin!).ToListAsync(cancel);
        var joins = await db.Relationships.Where(x => x.WorkspaceId == workspace).Select(x => new { x.FromColumnId, x.ToColumnId }).ToListAsync(cancel);
        string Label(string path) => schema.Find(path) is var (table, column) ? $"{table.Label} › {column.Label}" : path;
        return new AppOffer(row.Settings.AppName ?? row.Name, row.Settings.Url!, schema.Account ?? row.Settings.Account,
            [.. schema.Tables.Select(x => here.GetValueOrDefault(x.Name) is { } one ? new OfferedTable(x.Name, one.Table.Name, x.Description, x.Columns.Count, one.Import, one.Table.Id, one.Table.Physical is not null, one.Last)
                : new OfferedTable(x.Name, x.Label, x.Description, x.Columns.Count, 0, 0, false, null))],
            [.. schema.Relationships.Select(x => new OfferedPart(Id(x), Label(x.From), Label(x.To), Column(here, x.From) is { } from && Column(here, x.To) is { } to && joins.Any(y => y.FromColumnId == from.Id && y.ToColumnId == to.Id), Loaded(here, x.From, x.To)))],
            [.. schema.Measures.Select(x => new OfferedPart(x.Id, x.Name, x.Description ?? "", made.Contains(Origin(source, x.Id)), Tables(schema, x).All(y => Loaded(here, y))))],
            [.. schema.Dashboards.Select(x => new OfferedPart(x.Id, x.Name, x.Description ?? "", names.Contains(x.Name, StringComparer.CurrentCultureIgnoreCase),
                x.Tiles.SelectMany(y => (y.Measures ?? []).Concat(y.Lines ?? [])).Distinct().All(y => schema.Measures.FirstOrDefault(z => z.Id == y) is { } measure && Tables(schema, measure).All(z => Loaded(here, z)))))],
            here.Values.Any(x => x.Table.Physical is null && x.Last is null or { State: RunState.Running }));
    }

    /// <summary>Makes an import with its table for each table that is ticked, and starts it.</summary>
    public async Task<int> LoadAsync(Person person, long workspace, long source, IReadOnlyCollection<string> tables, Plan plan, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(tables);
        var (row, schema, here) = await LookAsync(person, workspace, source, cancel);
        var wanted = schema.Tables.Where(x => tables.Contains(x.Name) && !here.ContainsKey(x.Name)).ToList();
        if (wanted.Count == 0)
        {
            throw new RuleException("App.NoTable");
        }

        var taken = (await db.DataTables.Where(x => x.WorkspaceId == workspace).Select(x => x.Name).ToListAsync(cancel)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var made = new List<long>();
        foreach (var table in wanted)
        {
            var name = taken.Contains(table.Label) ? Fit($"{table.Label} ({row.Settings.AppName})", Limits.Name - 6) : table.Label;
            name = RowReader.Free(name, taken);
            var import = await imports.SaveAsync(person, workspace, 0, new ImportForm(name, source, name, new ReadSettings { Table = table.Name }, LoadMode.All, null, null, plan, 0), cancel);
            await db.DataTables.Where(x => db.Imports.Any(y => y.Id == import && y.DataTableId == x.Id)).ExecuteUpdateAsync(x => x.SetProperty(y => y.Description, table.Description), cancel);
            made.Add(import);
        }

        foreach (var import in made)
        {
            await _worker.StartAsync(import, false, cancel);
        }

        return made.Count;
    }

    /// <summary>Makes the relationships, measures and dashboards that are ticked, in this order. What does not work is said, the rest is made.</summary>
    /// <param name="ticked">For example <c>measure:revenue</c>.</param>
    public async Task<AppAdopted> AdoptAsync(Person person, long workspace, long source, IReadOnlyCollection<string> ticked, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(ticked);
        var (row, schema, here) = await LookAsync(person, workspace, source, cancel);
        var (made, problems, dashboard) = (0, new List<string>(), (long?)null);
        foreach (var one in schema.Relationships.Where(x => ticked.Contains("join:" + Id(x)) && Loaded(here, x.From, x.To)))
        {
            await DoAsync($"{one.From} → {one.To}", () => models.SaveRelationshipAsync(person, workspace, 0, new RelationshipForm(Column(here, one.From)!.Id, Column(here, one.To)!.Id, 0), cancel));
        }

        // a dashboard brings the measures it needs, a ratio the two it is made of
        var picked = schema.Dashboards.Where(x => ticked.Contains("dashboard:" + x.Id)).ToList();
        var wanted = picked.SelectMany(x => x.Tiles).SelectMany(x => (x.Measures ?? []).Concat(x.Lines ?? [])).Concat(schema.Measures.Where(x => ticked.Contains("measure:" + x.Id)).Select(x => x.Id)).ToHashSet();
        wanted.UnionWith(schema.Measures.Where(x => wanted.Contains(x.Id) && x.Kind == "ratio").SelectMany(x => new[] { x.Of!, x.To! }).ToList());
        var numbers = (await db.Measures.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.Origin != null).Select(x => new { x.Id, x.Origin }).ToListAsync(cancel)).DistinctBy(x => x.Origin).ToDictionary(x => x.Origin!, x => x.Id);
        long? Number(string? id) => numbers.TryGetValue(Origin(source, id), out var number) ? number : null;
        foreach (var one in schema.Measures.Where(x => wanted.Contains(x.Id) && Number(x.Id) is null).OrderBy(x => x.Kind == "ratio"))
        {
            await DoAsync(one.Name, async () =>
            {
                var names = (await models.MeasuresAsync(person, workspace, cancel)).Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var name = names.Contains(one.Name) ? RowReader.Free(Fit($"{one.Name} ({row.Settings.AppName})", Limits.Name - 6), names) : one.Name;
                var id = await models.SaveMeasureAsync(person, workspace, 0, Form(one, name, here, Number(one.Of), Number(one.To)), cancel);
                await db.Measures.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(y => y.Origin, Origin(source, one.Id)), cancel);
                numbers[Origin(source, one.Id)] = id;
                return id;
            });
        }

        foreach (var one in picked)
        {
            await DoAsync(one.Name, async () =>
            {
                var tiles = one.Tiles.Select((x, i) => DashboardRules.Normalise(Tile(x, here, Number) with { Id = FormattableString.Invariant($"t{i + 1}") })).ToList();
                var filters = one.Filters.Select(x => Column(here, x) ?? throw new RuleException("App.TableMissing")).Select((x, i) => new DashboardFilter
                {
                    Id = FormattableString.Invariant($"f{i + 1}"), Column = x.Id, Kind = x.Type is ColumnType.Date or ColumnType.DateTime ? FilterControl.Period : x.Type is ColumnType.Whole or ColumnType.Decimal ? FilterControl.Range : FilterControl.List,
                }).ToList();
                dashboard = await dashboards.CreateAsync(person, workspace, new DashboardForm(one.Name, one.Description, 0), new DashboardDocument { Pages = [new DashboardPage { Id = "p1", Tiles = DraftService.Place(tiles) }], Filters = filters }, cancel);
                await dashboards.PublishAsync(person, workspace, dashboard.Value, (await dashboards.DraftAsync(person, workspace, dashboard.Value, cancel)).Dashboard.Revision, cancel);
                return dashboard.Value;
            });
        }

        return new AppAdopted(made, problems, dashboard);

        async Task DoAsync(string name, Func<Task<long>> work)
        {
            try
            {
                await work();
                made++;
            }
            catch (RuleException ex)
            {
                db.ChangeTracker.Clear();
                problems.Add($"{name}: {TextCatalog.Get(person.Language, ex.Key, [.. ex.Values])}");
            }
        }
    }

    /// <summary>Gives the approval back before a source is deleted.</summary>
    internal static Task LeaveAsync(IServiceProvider services, DataSource source, CancellationToken cancel)
    {
        try
        {
            return services.GetRequiredService<MatAppClient>().LeaveAsync(services.GetRequiredService<SourceOpener>().Place(source), cancel);
        }
        catch (RuleException)
        {
            return Task.CompletedTask; // the token cannot be read any more
        }
    }

    /// <summary>A table that is taken over already.</summary>
    private sealed record Here(long Import, DataTable Table, RunView? Last);

    private async Task<(DataSource Source, AppSchema Schema, Dictionary<string, Here> Here)> LookAsync(Person person, long workspace, long source, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(person);
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        var row = await FindAsync(workspace, source, cancel);
        var schema = await TryAsync(limit => _apps.SchemaAsync(_opener.Place(row), limit), cancel); // in the language the rows come in, else the words of a proposal would not fit
        var known = await db.Imports.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.DataSourceId == source).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.Read, Table = x.DataTable!, x.DataTable!.Columns, Last = x.Runs.OrderByDescending(y => y.Id).FirstOrDefault() }).ToListAsync(cancel);
        var here = new Dictionary<string, Here>();
        foreach (var one in known.Where(x => x.Read.Table is not null))
        {
            one.Table.Columns = one.Columns;
            here.TryAdd(one.Read.Table!, new Here(one.Id, one.Table, one.Last is null ? null : ImportService.View(one.Last, person.Language)));
        }

        return (row, schema, here);
    }

    private async Task<DataSource> FindAsync(long workspace, long source, CancellationToken cancel) =>
        await db.DataSources.SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == source && x.Kind == SourceKind.App, cancel) ?? throw new NotFoundException();

    private static MeasureForm Form(AppMeasure one, string name, Dictionary<string, Here> here, long? of, long? to)
    {
        var format = one.Format switch { "money" => NumberFormat.Currency, "percent" => NumberFormat.Percent, _ => NumberFormat.Plain };
        var decimals = one.Decimals ?? (one.Kind is "count" or "distinct" ? 0 : 2);
        var currency = format == NumberFormat.Currency ? one.Currency switch { null or "EUR" => "€", var other => other } : null;
        if (one.Kind == "ratio")
        {
            return new MeasureForm(name, one.Description, MeasureKind.Ratio, null, null, of ?? throw new RuleException("App.TableMissing"), to ?? throw new RuleException("App.TableMissing"), null, format, decimals, currency, 0);
        }

        var table = here.GetValueOrDefault(one.Table!)?.Table ?? throw new RuleException("App.TableMissing");
        var column = one.Column is null ? null : Column(here, $"{one.Table}.{one.Column}") ?? throw new RuleException("App.TableMissing");
        if (one.Only is { } only)
        {
            var by = Column(here, $"{one.Table}.{only.Column}") ?? throw new RuleException("App.TableMissing");
            string Named(DataColumn x) => $"[{table.Name}].[{x.Name}]";
            var when = string.Join(" or ", only.Values.Select(x => by.Type == ColumnType.YesNo ? x == "true" ? Named(by) : $"not {Named(by)}" : by.Type == ColumnType.Whole && long.TryParse(x, out var whole) ? FormattableString.Invariant($"{Named(by)} = {whole}")
                : $"{Named(by)} = \"{x.Replace("\"", "\"\"", StringComparison.Ordinal)}\""));
            return new MeasureForm(name, one.Description, MeasureKind.Formula, table.Id, null, null, null, $"sum(if({when}, {(one.Kind == "count" ? "1" : Named(column!))}, 0))", format, decimals, currency, 0);
        }

        var kind = one.Kind switch { "sum" => MeasureKind.Sum, "count" => MeasureKind.Count, "distinct" => MeasureKind.DistinctCount, "average" => MeasureKind.Average, "min" => MeasureKind.Minimum, _ => MeasureKind.Maximum };
        return new MeasureForm(name, one.Description, kind, table.Id, column?.Id, null, null, null, format, decimals, currency, 0);
    }

    private static DashboardTile Tile(AppTile one, Dictionary<string, Here> here, Func<string?, long?> number)
    {
        long Measure(string id) => number(id) ?? throw new RuleException("App.TableMissing");
        DataColumn Known(string path) => Column(here, path) ?? throw new RuleException("App.TableMissing");
        QueryDimension Dimension(AppDimension x) => new(Known(x.Column).Id, x.Step is null ? TimeGranularity.None : Word<TimeGranularity>(x.Step));
        return new DashboardTile
        {
            Kind = Word<TileKind>(one.Kind), Title = one.Title, Measures = [.. (one.Measures ?? []).Select(Measure)], Lines = [.. (one.Lines ?? []).Select(Measure)], Rows = [.. (one.Rows ?? []).Select(Dimension)],
            Split = one.Split is { } split ? [Dimension(split)] : [], Filters = [.. (one.Only ?? []).Select(x => new QueryFilter(Known(x.Column).Id, FilterKind.In, x.Values))],
            Period = one is { Period: { } period, PeriodColumn: { } column } ? new QueryPeriod(Known(column).Id, Word<PeriodKind>(period)) : null, Compare = one.Compare is { } compare ? Word<Compare>(compare) : Compare.None,
            Trend = one.Trend is { } trend ? new QueryDimension(Known(trend).Id, TimeGranularity.Month) : null, Top = one.Top ?? 0, Lying = one.Lying ?? false, Stacked = one.Stacked ?? false, Wanted = one.Wanted is { } wanted ? Word<Wanted>(wanted) : Wanted.None,
        };
    }

    private static T Word<T>(string text) where T : struct, Enum =>
        text.Length > 0 && char.IsAsciiLetter(text[0]) && Enum.TryParse<T>(text, true, out var known) && Enum.IsDefined(known) ? known : throw new RuleException("Load.App.Broken", null, text.Length > 80 ? text[..80] : text);

    private static IEnumerable<string> Tables(AppSchema schema, AppMeasure one) => one.Kind == "ratio" ? schema.Measures.Where(x => x.Id == one.Of || x.Id == one.To).Select(x => x.Table!) : [one.Table!];

    private static DataColumn? Column(Dictionary<string, Here> here, string path) =>
        path.Split('.') is [var table, var column] && here.GetValueOrDefault(table)?.Table is { Physical: not null } known ? known.Columns.FirstOrDefault(x => x.SourceName == column && x.Formula is null) : null;

    private static bool Loaded(Dictionary<string, Here> here, params string[] paths) => paths.All(x => here.GetValueOrDefault(x.Split('.')[0])?.Table.Physical is not null);

    private static string Id(AppRelationship one) => one.From + "-" + one.To;

    private static string Origin(long source, string? id) => FormattableString.Invariant($"s{source}:{id}");

    private static string Fit(string text, int most) => text.Length > most ? text[..most] : text;

    private static string? Short(string? name) => string.IsNullOrWhiteSpace(name) ? null : Fit(name.Trim(), Limits.PersonName);

    private Ticket? Open(string? text)
    {
        try
        {
            return string.IsNullOrEmpty(text) ? null : JsonSerializer.Deserialize<Ticket>(_seal.Unprotect(text));
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException)
        {
            return null;
        }
    }

    /// <summary>A page waits half a minute, not longer.</summary>
    private static async Task<T> TryAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            return await work(limit.Token);
        }
        catch (Exception ex) when (!cancel.IsCancellationRequested)
        {
            throw limit.IsCancellationRequested ? new RuleException("Load.NoAnswer") : ImportRunner.Explain(ex);
        }
    }
}
