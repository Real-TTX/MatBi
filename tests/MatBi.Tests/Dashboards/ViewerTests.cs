using System.Net;
using MatBi.Core.Dashboards;
using MatBi.Core.Model;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Model;
using MatBi.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Dashboards;

/// <summary>What the browser gets of a dashboard, and what it does not get.</summary>
public sealed class ViewerTests(TestApp app) : IClassFixture<TestApp>
{
    [SkippableFact]
    public async Task Somebody_who_looks_gets_the_published_version_and_never_the_draft()
    {
        TestApp.Need();
        var (world, id, _) = await BoardAsync();
        var draft = new DashboardDocument { Pages = [new DashboardPage { Id = "p1", Tiles = [new DashboardTile { Id = "secret", Kind = TileKind.Text, Text = "Not yet", W = 4, H = 2 }] }] };
        await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().SaveDraftAsync(world.Owner, world.Workspace, id, draft, 1));
        var at = $"/w/{world.Workspace}/dashboards/{id}";

        using var reader = await app.SignInAsync((await world.ReaderAsync("Look")).Email);
        Assert.Contains("data-tile=\"t1\"", await TextAsync(reader, at), StringComparison.Ordinal);
        Assert.DoesNotContain("secret", await TextAsync(reader, at), StringComparison.Ordinal);
        foreach (var closed in (string[])[$"{at}?version=draft", $"{at}/data?handler=Tile&version=draft&tile=secret", $"{at}/data?handler=Tile&version=1&tile=secret", $"{at}/data?handler=Bar&version=draft", $"{at}/data?handler=Rows&version=draft&tile=t1",
            $"{at}/data?handler=Tile&version=1&tile=t9", $"{at}/data?handler=Image&version=1&tile=t1", $"/w/{world.Workspace}/dashboards/999999"])
        {
            Assert.True(await StatusAsync(reader, closed) is HttpStatusCode.NotFound or HttpStatusCode.Forbidden, closed);
        }

        foreach (var closed in (string[])[$"{at}/edit", $"{at}/settings", $"{at}/versions", $"/w/{world.Workspace}/dashboards/new"])
        {
            Assert.True(await StatusAsync(reader, closed) is HttpStatusCode.NotFound or HttpStatusCode.Forbidden, closed);
        }

        using var stranger = await app.SignInAsync((await app.PersonAsync("Stranger" + Guid.NewGuid().ToString("N")[..6])).Email);
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(stranger, $"{at}/data?handler=Tile&version=1&tile=t1"));
        using var owner = await app.SignInAsync(world.Owner.Email);
        Assert.Contains("Not yet", await TextAsync(owner, $"{at}/data?handler=Tile&version=draft&tile=secret"), StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task A_made_up_filter_or_click_shows_a_sentence_and_no_numbers()
    {
        TestApp.Need();
        var (world, id, region) = await BoardAsync();
        using var reader = await app.SignInAsync((await world.ReaderAsync("Forge")).Email);
        var tile = $"/w/{world.Workspace}/dashboards/{id}/data?handler=Tile&version=1&tile=t1";
        Assert.Contains("415", await TextAsync(reader, tile), StringComparison.Ordinal);
        Assert.Contains("318", await TextAsync(reader, tile + "&f.f1=Nord"), StringComparison.Ordinal);
        Assert.Contains("97", await TextAsync(reader, tile + $"&x=t2:0:{Uri.EscapeDataString("Süd")}"), StringComparison.Ordinal);
        foreach (var forged in (string[])["&f.f9=Nord", $"&f.{region}=Nord", "&x=t2:1:Nord", "&x=t9:0:Nord", "&d=t2:Nord"])
        {
            var html = await TextAsync(reader, tile + forged);
            Assert.True(html.Contains("data-retry", StringComparison.Ordinal) && !html.Contains("415", StringComparison.Ordinal), forged);
        }
    }

    [SkippableFact]
    public async Task A_broken_tile_says_so_and_the_others_go_on()
    {
        TestApp.Need();
        var (world, id, _) = await BoardAsync();
        using var reader = await app.SignInAsync((await world.ReaderAsync("Broken")).Email);
        await app.WithAsync(async sp =>
        {
            var model = sp.GetRequiredService<ModelService>();
            var way = (await model.RelationshipsAsync(world.Owner, world.Workspace)).Single(x => x.FromTable == "Sales" && x.ToTable == "Customers");
            await model.DeleteRelationshipAsync(world.Owner, world.Workspace, way.Id);
        });
        var at = $"/w/{world.Workspace}/dashboards/{id}/data?handler=Tile&version=1&tile=";
        var html = await TextAsync(reader, at + "t2");
        Assert.Contains("data-retry", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-chart", html, StringComparison.Ordinal);
        Assert.Contains("415", await TextAsync(reader, at + "t1"), StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task A_newer_version_tells_the_open_page()
    {
        TestApp.Need();
        var (world, id, _) = await BoardAsync();
        using var reader = await app.SignInAsync((await world.ReaderAsync("Newer")).Email);
        await app.WithAsync(async sp =>
        {
            var dashboards = sp.GetRequiredService<DashboardService>();
            var draft = await dashboards.DraftAsync(world.Owner, world.Workspace, id);
            var revision = await dashboards.SaveDraftAsync(world.Owner, world.Workspace, id, draft.Document with { Filters = [] }, draft.Dashboard.Revision);
            await dashboards.PublishAsync(world.Owner, world.Workspace, id, revision);
        });
        Assert.Equal(HttpStatusCode.ResetContent, await StatusAsync(reader, $"/w/{world.Workspace}/dashboards/{id}/data?handler=Tile&version=1&tile=t1"));
    }

    [SkippableFact]
    public async Task The_star_is_stored_for_the_person()
    {
        TestApp.Need();
        var (world, id, _) = await BoardAsync();
        var person = await world.ReaderAsync("Star");
        using var reader = await app.SignInAsync(person.Email);
        var page = await TextAsync(reader, $"/w/{world.Workspace}/dashboards/{id}");
        var token = System.Text.RegularExpressions.Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        using var fields = new FormUrlEncodedContent([new("on", "true"), new("__RequestVerificationToken", token)]);
        Assert.Equal(HttpStatusCode.Redirect, (await reader.PostAsync(new Uri($"/w/{world.Workspace}/dashboards/{id}?handler=Favourite", UriKind.Relative), fields)).StatusCode);
        Assert.True((await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().OpenAsync(person, world.Workspace, id))).Favourite);
        Assert.False((await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().OpenAsync(world.Owner, world.Workspace, id))).Favourite);
    }

    /// <summary>A key figure of all sales and bars by region.</summary>
    private async Task<(SalesWorld World, long Id, long Region)> BoardAsync()
    {
        var world = await SalesWorld.MakeAsync(app);
        var (sales, region) = (await world.MeasureAsync("Umsatz", MeasureKind.Sum, "Sales.Betrag"), await world.ColumnAsync("Regions.Name"));
        var id = await world.BoardAsync(
            [
                new DashboardTile { Id = "t1", Kind = TileKind.Number, W = 3, H = 4, Measures = [sales] },
                new DashboardTile { Id = "t2", Kind = TileKind.Bar, X = 3, W = 6, H = 6, Measures = [sales], Rows = [new QueryDimension(region)] },
            ],
            new DashboardFilter { Id = "f1", Kind = FilterControl.List, Column = region });
        return (world, id, region);
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient browser, string page) => (await browser.GetAsync(new Uri(page, UriKind.Relative))).StatusCode;

    private static async Task<string> TextAsync(HttpClient browser, string page) => await (await browser.GetAsync(new Uri(page, UriKind.Relative))).Content.ReadAsStringAsync();
}
