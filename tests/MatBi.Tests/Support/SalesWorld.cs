using System.Text;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Imports;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Sources;
using MatBi.Infrastructure.Tables;
using MatBi.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Support;

/// <summary>
/// A small company whose numbers can be added up by hand: Sales and Targets hang on the calendar, Sales on Customers, Customers and Targets on Regions. Region 1 is Nord, 2 is Süd.
/// </summary>
internal sealed class SalesWorld(TestApp app, Person owner, long workspace)
{
    public const string Regions = "Nr;Name\n1;Nord\n2;Süd\n";
    public const string Customers = "Nr;Kunde;Region\n10;Anna;1\n11;Bert;2\n12;Cara;1\n";
    public const string Sales = "Datum;KundeNr;Betrag;Menge\n2024-02-29;10;100;1\n2025-01-15;10;10;1\n2025-01-31;11;20;2\n2025-02-28;10;40;4\n2025-04-10;12;80;1\n"
        + "2026-01-10;10;11;1\n2026-01-20;11;22;1\n2026-03-05;12;33;3\n2026-03-30;10;44;2\n2026-03-31;11;55;5\n";
    public const string Targets = "Monat;RegionNr;Betrag\n2026-01-01;1;100\n2026-01-01;2;200\n2026-02-01;1;50\n2026-03-01;2;300\n";

    public Person Owner => owner;

    public long Workspace => workspace;

    public Dictionary<string, long> Imports { get; } = [];

    public static async Task<SalesWorld> MakeAsync(TestApp app, bool connected = true)
    {
        var owner = await app.PersonAsync("W" + Guid.NewGuid().ToString("N")[..8], AppRole.Creator);
        var world = new SalesWorld(app, owner, await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().CreateAsync(owner, new WorkspaceForm("Sales", null, "#6d5df6", false, 0))));
        await world.LoadAsync("Regions", Regions);
        await world.LoadAsync("Customers", Customers);
        await world.LoadAsync("Sales", Sales);
        await world.LoadAsync("Targets", Targets);
        await app.WithAsync(sp => sp.GetRequiredService<OwnTableService>().SaveCalendarAsync(owner, world.Workspace, 0, new CalendarForm("Calendar", null, 2024, 2026, "", "en", 0)));
        if (connected)
        {
            await world.ConnectAsync("Sales.KundeNr", "Customers.Nr");
            await world.ConnectAsync("Customers.Region", "Regions.Nr");
            await world.ConnectAsync("Targets.RegionNr", "Regions.Nr");
            await world.ConnectAsync("Sales.Datum", "Calendar.Date");
            await world.ConnectAsync("Targets.Monat", "Calendar.Date");
        }

        return world;
    }

    public async Task LoadAsync(string name, string csv)
    {
        Imports[name] = await app.WithAsync(sp => sp.GetRequiredService<ImportService>().FromFileAsync(owner, workspace, name + ".csv", new MemoryStream(Encoding.UTF8.GetBytes(csv))));
        await EndAsync(name);
    }

    /// <summary>Loads other rows into a table that is there.</summary>
    public async Task ReloadAsync(string name, string csv)
    {
        await app.WithAsync(async sp =>
        {
            var sources = sp.GetRequiredService<DataSourceService>();
            var source = (await sources.ListAsync(owner, workspace)).Single(x => x.Name == name);
            await sources.SaveAsync(owner, workspace, source.Id, new SourceForm(name, SourceKind.File, new SourceSettings(), null, source.Version, name + ".csv", new MemoryStream(Encoding.UTF8.GetBytes(csv))));
            await sp.GetRequiredService<ImportService>().StartAsync(owner, workspace, Imports[name]);
        });
        await EndAsync(name);
    }

    private async Task EndAsync(string name)
    {
        for (var i = 0; i < 200; i++)
        {
            if ((await app.WithAsync(sp => sp.GetRequiredService<ImportService>().OpenAsync(owner, workspace, Imports[name]))).Last is { State: not RunState.Running } last)
            {
                Assert.Equal((RunState.Done, null), (last.State, last.Error));
                return;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException();
    }

    public async Task<long> TableAsync(string name) => (await app.WithAsync(sp => sp.GetRequiredService<TableService>().ListAsync(owner, workspace))).Single(x => x.Name == name).Id;

    /// <param name="name">As in Sales.Datum.</param>
    public async Task<long> ColumnAsync(string name)
    {
        var table = await TableAsync(name.Split('.')[0]);
        return (await app.WithAsync(sp => sp.GetRequiredService<TableService>().ColumnsAsync(owner, workspace, table))).Single(x => x.Name == name.Split('.')[1]).Id;
    }

    public async Task<long> ConnectAsync(string from, string to)
    {
        var form = new RelationshipForm(await ColumnAsync(from), await ColumnAsync(to), 0);
        return await app.WithAsync(sp => sp.GetRequiredService<ModelService>().SaveRelationshipAsync(owner, workspace, 0, form));
    }

    public async Task<long> MeasureAsync(string name, MeasureKind kind, string? column = null, string? table = null, string? formula = null, long? above = null, long? below = null)
    {
        var form = new MeasureForm(name, null, kind, table is null ? null : await TableAsync(table), column is null ? null : await ColumnAsync(column), above, below, formula, NumberFormat.Plain, 2, null, 0);
        return await app.WithAsync(sp => sp.GetRequiredService<ModelService>().SaveMeasureAsync(owner, workspace, 0, form));
    }

    /// <summary>Asks as if it were another day.</summary>
    public Task<QueryResult> AskAsync(DataQuery query, string today = "2026-03-30", Person? person = null) => app.WithAsync(sp =>
        new QueryService(sp.GetRequiredService<MatBiDbContext>(), sp.GetRequiredService<WorkspaceService>(), new Clock(DateTimeOffset.Parse(today + "T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture)))
            .RunAsync(person ?? owner, workspace, query));

    /// <summary>Asks a stored dashboard for a tile, as if it were another day.</summary>
    /// <param name="fields">As in the address: <c>f.f1=Nord&amp;x=t2:0:Anna</c>.</param>
    public Task<T> TilesAsync<T>(Func<TileService, Task<T>> work, string today = "2026-03-30") => app.WithAsync(sp =>
    {
        var (db, workspaces, clock) = (sp.GetRequiredService<MatBiDbContext>(), sp.GetRequiredService<WorkspaceService>(), new Clock(DateTimeOffset.Parse(today + "T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture)));
        return work(new TileService(new DashboardService(db, workspaces, clock), new QueryService(db, workspaces, clock), db, sp.GetRequiredService<QueryGate>()));
    });

    public static TileRequest Request(string tile, string address = "") => new(tile, [.. address.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('=', 2)).GroupBy(x => x[0])
        .Select(x => new KeyValuePair<string, IReadOnlyList<string>>(x.Key, [.. x.Select(y => Uri.UnescapeDataString(y[1]))]))]);

    /// <summary>Makes a dashboard with one page and publishes it.</summary>
    public async Task<long> BoardAsync(IReadOnlyList<DashboardTile> tiles, params DashboardFilter[] filters)
    {
        var form = new DashboardForm("Board", null, 0);
        var id = await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().CreateAsync(owner, workspace, form, new DashboardDocument { Pages = [new DashboardPage { Id = "p1", Tiles = tiles }], Filters = filters }));
        await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().PublishAsync(owner, workspace, id, 1));
        return id;
    }

    public async Task<Person> ReaderAsync(string name)
    {
        var reader = await app.PersonAsync(name + Guid.NewGuid().ToString("N")[..8]);
        await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().ShareAsync(owner, workspace, "p" + reader.Id, WorkspaceLevel.View));
        return reader;
    }

    /// <summary>The lines as text: keys, then values, then what they are compared with.</summary>
    public static string[] Lines(QueryResult result) => [.. result.Rows.Select(Line)];

    public static string Line(ResultRow row) => string.Join("|", row.Keys.Select((x, i) => row.IsRest(i) ? "\u0001rest" : x).Concat(row.Values).Concat(row.Compared).Select(x => x switch
    {
        null => "-",
        "\u0001rest" => "*",
        DateOnly day => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        decimal number => number.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture),
        _ => Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture),
    }));

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
