using System.Net;
using MatBi.Core.Dashboards;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Dashboards;
using MatBi.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Dashboards;

/// <summary>The limit on the page "Explore", and how a view becomes a tile.</summary>
public sealed class ExploreTests(TestApp app) : IClassFixture<TestApp>
{
    [SkippableFact]
    public async Task The_largest_and_the_others_of_an_address()
    {
        TestApp.Need();
        var (world, sum, customer) = await MakeAsync();
        using var browser = await app.SignInAsync(world.Owner.Email);
        var all = await browser.GetStringAsync(new Uri($"/w/{world.Workspace}/explore?m={sum}&d={customer}", UriKind.Relative));
        Assert.DoesNotContain("210", all, StringComparison.Ordinal);
        var top = await browser.GetStringAsync(new Uri($"/w/{world.Workspace}/explore?m={sum}&d={customer}&n=1", UriKind.Relative));
        Assert.Contains("205", top, StringComparison.Ordinal);
        Assert.Contains("Others", top, StringComparison.Ordinal);
        Assert.Contains("210", top, StringComparison.Ordinal); // Bert 97 and Cara 113
        Assert.DoesNotContain("Cara", top, StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task A_view_becomes_a_tile_of_a_new_and_of_an_old_dashboard()
    {
        TestApp.Need();
        var (world, sum, customer) = await MakeAsync();
        var day = await world.ColumnAsync("Sales.Datum");
        using var browser = await app.SignInAsync(world.Owner.Email);
        var add = $"/w/{world.Workspace}/dashboards/add?";
        var made = await TestApp.SendAsync(browser, $"{add}m={sum}&d={customer}&n=1&pk=ThisYear&p={day}", ("Board", "new"), ("Name", "Taken"));
        Assert.Equal(HttpStatusCode.Redirect, made.StatusCode);
        var board = Assert.Single(await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().ListAsync(world.Owner, world.Workspace)));
        Assert.Equal($"/w/{world.Workspace}/dashboards/{board.Id}/edit?t=t1", made.Headers.Location!.ToString());
        Assert.Equal($"/w/{world.Workspace}/dashboards/{board.Id}/edit?t=t2", (await TestApp.SendAsync(browser, $"{add}m={sum}&d={day}:{(int)TimeGranularity.Month}&s={customer}", ("Board", $"{board.Id}"), ("Title", "By month"))).Headers.Location!.ToString());

        var tiles = (await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().DraftAsync(world.Owner, world.Workspace, board.Id))).Document.Pages[0].Tiles;
        Assert.Equal((TileKind.Bar, 1, PeriodKind.ThisYear, 0, (string?)null), (tiles[0].Kind, tiles[0].Top, tiles[0].Period!.Kind, tiles[0].Y, tiles[0].Title));
        Assert.Equal((TileKind.Line, 0, tiles[0].H, "By month"), (tiles[1].Kind, tiles[1].Top, tiles[1].Y, tiles[1].Title));
        Assert.Equal(customer, Assert.Single(tiles[1].Split).Column);

        // what the workspace does not know does not become a tile
        Assert.Equal(HttpStatusCode.OK, (await TestApp.SendAsync(browser, $"{add}m=999999&d={customer}", ("Board", $"{board.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TestApp.SendAsync(browser, $"{add}m={sum}", ("Board", "999999"))).StatusCode);
    }

    private async Task<(SalesWorld World, long Sum, long Customer)> MakeAsync()
    {
        var world = await SalesWorld.MakeAsync(app);
        return (world, await world.MeasureAsync("Umsatz", MeasureKind.Sum, "Sales.Betrag"), await world.ColumnAsync("Customers.Kunde"));
    }
}
