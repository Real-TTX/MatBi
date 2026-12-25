using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Model;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Support;

/// <summary>
/// A published dashboard of the <see cref="SalesWorld"/> with everything that can be shared, exported and sent: a key figure, bars by region, a table and a filter. All sales are 415, those of the
/// region Nord 318, those of Süd 97. A second dashboard and a second measure belong to nobody else.
/// </summary>
internal sealed record SharedBoard(TestApp App, SalesWorld Sales, long Id, long Other, long Amount, long Secret, long Region, long Day)
{
    public Person Owner => Sales.Owner;

    public long Workspace => Sales.Workspace;

    public string At => $"/w/{Workspace}/dashboards/{Id}";

    public static async Task<SharedBoard> MakeAsync(TestApp app)
    {
        var sales = await SalesWorld.MakeAsync(app);
        var (amount, secret) = (await sales.MeasureAsync("Umsatz", MeasureKind.Sum, "Sales.Betrag"), await sales.MeasureAsync("Marge", MeasureKind.Sum, "Sales.Menge"));
        var (region, day, customer) = (await sales.ColumnAsync("Regions.Name"), await sales.ColumnAsync("Calendar.Date"), await sales.ColumnAsync("Customers.Kunde"));
        var id = await sales.BoardAsync(
            [
                new DashboardTile { Id = "t1", Kind = TileKind.Number, Title = "Gesamt", Measures = [amount], W = 3, H = 3 },
                new DashboardTile { Id = "t2", Kind = TileKind.Bar, Measures = [amount], Rows = [new QueryDimension(region)], X = 3, W = 5, H = 6 },
                new DashboardTile { Id = "t3", Kind = TileKind.Table, Measures = [amount], Rows = [new QueryDimension(customer)], X = 8, W = 4, H = 6 },
                new DashboardTile { Id = "t4", Kind = TileKind.Line, Measures = [amount], Rows = [new QueryDimension(day, TimeGranularity.Month)], Y = 6, W = 12, H = 6 },
            ],
            new DashboardFilter { Id = "f1", Column = region, Kind = FilterControl.List }, new DashboardFilter { Id = "f2", Column = day, Kind = FilterControl.Period });
        var other = await sales.BoardAsync([new DashboardTile { Id = "t1", Kind = TileKind.Number, Title = "Verborgen", Measures = [secret], W = 3, H = 3 }]);
        return new SharedBoard(app, sales, id, other, amount, secret, region, day);
    }

    /// <summary>Somebody without the workspace.</summary>
    public Task<Person> StrangerAsync(string name) => App.PersonAsync(name + Guid.NewGuid().ToString("N")[..8]);

    public Task GiveAsync(Person person, WorkspaceLevel level = WorkspaceLevel.View) => App.WithAsync(sp => sp.GetRequiredService<DashboardAccessService>().ShareAsync(Owner, Workspace, Id, "p" + person.Id, level));

    /// <summary>From now on the table of the regions has a rule, and the person sees this one only.</summary>
    public Task<long> LimitAsync(Person person, string region) => App.WithAsync(sp => sp.GetRequiredService<RowRuleService>().SaveAsync(Owner, Workspace, 0, new RowRuleForm(Region, "p" + person.Id, [region], 0)));

    public Task<TileData> TileAsync(Person person, string tile, string address = "", long? board = null) => Sales.TilesAsync(x => x.TileAsync(person, Workspace, board ?? Id, null, SalesWorld.Request(tile, address)));

    public async Task<string[]> LinesAsync(Person person, string tile, string address = "") => SalesWorld.Lines((await TileAsync(person, tile, address)).Result!);
}
