using System.Net;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.People;
using MatBi.Infrastructure.Workspaces;
using MatBi.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Sharing;

/// <summary>One dashboard for somebody, and nothing else of its workspace.</summary>
public sealed class DashboardAccessTests(TestApp app) : IClassFixture<TestApp>
{
    [SkippableFact]
    public async Task Somebody_with_one_dashboard_gets_nothing_else_of_the_workspace()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var person = await board.StrangerAsync("One");
        using var browser = await app.SignInAsync(person.Email);
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(browser, board.At));
        await board.GiveAsync(person);

        Assert.Equal(["415"], await board.LinesAsync(person, "t1"));
        Assert.Equal(["Nord|318", "Süd|97"], await board.LinesAsync(person, "t2"));
        foreach (var closed in (string[])["", "/dashboards", "/explore", $"/explore?m={board.Amount}", "/tables", $"/tables/{await board.Sales.TableAsync("Sales")}", "/model", "/measures", "/rights", "/access", "/settings", "/imports", "/sources", "/dashboards/draft", "/dashboards/new", $"/dashboards/{board.Other}",
            $"/dashboards/{board.Other}/data?handler=Tile&tile=t1", $"/dashboards/{board.Id}/edit", $"/dashboards/{board.Id}/settings", $"/dashboards/{board.Id}/versions", $"/dashboards/{board.Id}/share", $"/dashboards/{board.Id}?version=draft"])
        {
            Assert.True(await StatusAsync(browser, $"/w/{board.Workspace}{closed}") is HttpStatusCode.NotFound or HttpStatusCode.Forbidden, closed);
        }

        await Assert.ThrowsAsync<NotFoundException>(() => app.WithAsync(sp => sp.GetRequiredService<ModelService>().CatalogAsync(person, board.Workspace)));
        await Assert.ThrowsAsync<NotFoundException>(() => app.WithAsync(sp => sp.GetRequiredService<QueryService>().RunAsync(person, board.Workspace, new DataQuery { Measures = [board.Amount] })));
        await Assert.ThrowsAsync<NotFoundException>(() => board.TileAsync(person, "t1", board: board.Other));

        // what it is found by, and no name of the workspace, of a table, of another measure or of another dashboard on any page
        foreach (var page in (string[])["/", "/shared", "/workspaces", board.At, $"{board.At}/data?handler=Tile&tile=t2", $"{board.At}/data?handler=Bar", $"{board.At}/data?handler=Rows&tile=t2&v=0%3ANord&m=0"])
        {
            var html = await TextAsync(browser, page);
            Assert.True(page == "/workspaces" || page.Contains("data?", StringComparison.Ordinal) || html.Contains("Board", StringComparison.Ordinal), page);
            foreach (var name in (string[])["Sales", "Customers", "Regions", "Targets", "Calendar", "Marge", "Verborgen"])
            {
                Assert.False(html.Contains(name, StringComparison.Ordinal), $"{page}: {name}");
            }
        }

        // the rows behind a value hold the columns of the dashboard and no others
        var rows = await board.Sales.TilesAsync(x => x.RowsAsync(person, board.Workspace, board.Id, null, SalesWorld.Request("t2"), ["0:Nord"], 0, 1));
        Assert.Equal(["Name"], rows.Columns.Select(x => x.Name));

        await RemoveAsync(board, person);
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(browser, board.At));
        Assert.Empty(await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().SharedAsync(person)));
    }

    [SkippableFact]
    public async Task The_rights_on_rows_count_without_the_workspace_too()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var (north, nobody) = (await board.StrangerAsync("North"), await board.StrangerAsync("Nobody"));
        await board.GiveAsync(north);
        await board.GiveAsync(nobody);
        await board.LimitAsync(north, "Nord");

        Assert.Equal(["318"], await board.LinesAsync(north, "t1"));
        Assert.Equal(["Nord|318"], await board.LinesAsync(north, "t2"));
        Assert.Equal(["Anna|205", "Cara|113"], await board.LinesAsync(north, "t3"));
        Assert.Equal(["-"], await board.LinesAsync(nobody, "t1")); // no rule meets them: no rows
        Assert.Empty(await board.LinesAsync(nobody, "t2"));

        // forged: another value, a filter that is not there, a column nobody has put in
        Assert.Equal(["-"], await board.LinesAsync(north, "t1", "f.f1=Süd"));
        var values = await board.Sales.TilesAsync(x => x.ValuesAsync(north, board.Workspace, board.Id, null, "f1", null, 1));
        Assert.Equal(["Nord"], values.Values);
        foreach (var forged in (string[])["f.f9=Nord", $"f.{board.Region}=Nord", "x=t2:1:Nord"])
        {
            await Assert.ThrowsAsync<RuleException>(() => board.LinesAsync(north, "t1", forged));
        }

        // a hidden column stays hidden, although the dashboard shows it
        await app.WithAsync(async sp =>
        {
            var tables = sp.GetRequiredService<Infrastructure.Tables.TableService>();
            var (table, column) = (await board.Sales.TableAsync("Customers"), await board.Sales.ColumnAsync("Customers.Kunde"));
            var one = (await tables.ColumnsAsync(board.Owner, board.Workspace, table)).Single(x => x.Id == column);
            await tables.SaveColumnAsync(board.Owner, board.Workspace, table, column, new Infrastructure.Tables.ColumnForm(one.Name, null, Core.Data.Notation.Automatic, one.Version, true));
        });
        Assert.Equal("Tile.Gone", (await Assert.ThrowsAsync<RuleException>(() => board.LinesAsync(north, "t3"))).Key);
    }

    [SkippableFact]
    public async Task Whoever_edits_only_the_dashboard_works_with_what_it_holds()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var person = await board.StrangerAsync("Edits");
        await board.GiveAsync(person, WorkspaceLevel.Edit);
        await board.LimitAsync(person, "Nord");
        var customer = await board.Sales.ColumnAsync("Customers.Kunde");
        var foreign = await board.Sales.ColumnAsync("Targets.Betrag");

        var draft = await With(x => x.DraftAsync(person, board.Workspace, board.Id));
        var catalog = await app.WithAsync(sp => sp.GetRequiredService<ModelService>().CatalogAsync(draft.Reading));
        Assert.Equal(new[] { board.Region, board.Day, customer }.Order(), catalog.Tables.SelectMany(x => x.Columns).Select(x => x.Id).Order());
        Assert.Equal(board.Amount, Assert.Single(catalog.Measures).Id);
        Assert.All(catalog.Tables, x => Assert.Equal("", x.Name));

        // what is in there can be put together anew, also after a tile was taken out and saved
        var page = draft.Document.Pages[0];
        var less = draft.Document with { Pages = [page with { Tiles = [page.Tiles[0]] }], Filters = [] };
        Assert.Equal(2, await With(x => x.SaveDraftAsync(person, board.Workspace, board.Id, less, 1)));
        Assert.Equal(3, await With(x => x.SaveDraftAsync(person, board.Workspace, board.Id, draft.Document, 2)));
        Assert.Equal("318", SalesWorld.Line((await PreviewAsync(new DashboardTile { Id = "t1", Kind = TileKind.Number, Measures = [board.Amount] })).Result!.Rows[0]));

        // nothing else, neither to look at nor to store
        foreach (var bad in (DashboardTile[])[new() { Id = "t1", Kind = TileKind.Number, Measures = [board.Secret] }, new() { Id = "t1", Kind = TileKind.Table, Rows = [new QueryDimension(foreign)] }])
        {
            Assert.Equal("Tile.Gone", (await Assert.ThrowsAsync<RuleException>(() => PreviewAsync(bad))).Key);
            Assert.Equal("Dashboard.NotOffered", (await Assert.ThrowsAsync<RuleException>(() => With(x => x.SaveDraftAsync(person, board.Workspace, board.Id, draft.Document with { Pages = [page with { Tiles = [bad] }] }, 3)))).Key);
        }

        var image = await With(x => x.AddImageAsync(board.Owner, board.Workspace, board.Other, "a.png", new MemoryStream(Png)));
        await Assert.ThrowsAsync<NotFoundException>(() => With(x => x.ImageAsync(person, board.Workspace, board.Id, image)));
        var picture = new DashboardTile { Id = "t1", Kind = TileKind.Image, Image = image };
        Assert.Equal("Dashboard.NotOffered", (await Assert.ThrowsAsync<RuleException>(() => With(x => x.SaveDraftAsync(person, board.Workspace, board.Id, draft.Document with { Pages = [page with { Tiles = [picture] }] }, 3)))).Key);
        var own = await With(x => x.AddImageAsync(person, board.Workspace, board.Id, "b.png", new MemoryStream(Png)));
        await With(x => x.ImageAsync(person, board.Workspace, board.Id, own));

        Assert.Equal(2, await With(x => x.PublishAsync(person, board.Workspace, board.Id, 3)));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<DashboardService>().DeleteAsync(person, board.Workspace, board.Id)));
        await Assert.ThrowsAsync<NotFoundException>(() => With(x => x.DuplicateAsync(person, board.Workspace, board.Id, y => y)));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<DashboardAccessService>().ListAsync(person, board.Workspace, board.Id)));

        using var browser = await app.SignInAsync(person.Email);
        foreach (var address in (string[])["/edit", "/settings", "/versions"])
        {
            var html = await TextAsync(browser, board.At + address);
            foreach (var name in (string[])["Sales", "Customers", "Regions", "Targets", "Calendar", "Marge", "Verborgen"])
            {
                Assert.False(html.Contains(name, StringComparison.Ordinal), $"{address}: {name}");
            }
        }

        // what somebody of the workspace adds, they can use from then on
        var grown = draft.Document with { Pages = [page with { Tiles = [.. page.Tiles, new DashboardTile { Id = "t9", Kind = TileKind.Number, Measures = [board.Secret], Y = 20 }] }] };
        await With(x => x.SaveDraftAsync(board.Owner, board.Workspace, board.Id, grown, 3));
        Assert.Equal("13", SalesWorld.Line((await PreviewAsync(new DashboardTile { Id = "t1", Kind = TileKind.Number, Measures = [board.Secret] })).Result!.Rows[0]));

        Task<TileData> PreviewAsync(DashboardTile tile) => board.Sales.TilesAsync(x => x.PreviewAsync(person, board.Workspace, board.Id, new DashboardDocument { Pages = [new DashboardPage { Id = "p1", Tiles = [tile] }] }, SalesWorld.Request("t1")));
    }

    [SkippableFact]
    public async Task A_limited_dashboard_is_there_for_the_people_of_its_list_only()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var (reader, named, editor) = (await board.Sales.ReaderAsync("Reader"), await board.Sales.ReaderAsync("Named"), await board.StrangerAsync("Editor"));
        await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().ShareAsync(board.Owner, board.Workspace, "p" + editor.Id, WorkspaceLevel.Edit));
        await board.GiveAsync(named, WorkspaceLevel.Edit);
        Assert.Equal(["415"], await board.LinesAsync(reader, "t1"));

        await app.WithAsync(sp => sp.GetRequiredService<DashboardAccessService>().LimitAsync(board.Owner, board.Workspace, board.Id, true));
        foreach (var person in (Person[])[reader, editor])
        {
            await Assert.ThrowsAsync<NotFoundException>(() => board.LinesAsync(person, "t1"));
            Assert.Equal(board.Other, Assert.Single(await With(x => x.ListAsync(person, board.Workspace))).Id);
            Assert.DoesNotContain(await With(x => x.HomeAsync(person)), x => x.Id == board.Id);
        }

        await Assert.ThrowsAsync<NotFoundException>(() => With(x => x.DraftAsync(editor, board.Workspace, board.Id)));
        Assert.Equal(["415"], await board.LinesAsync(named, "t1"));
        Assert.Equal(["415"], await board.LinesAsync(board.Owner, "t1")); // whoever manages the workspace

        // the name does not get out when the editor deletes what it needs
        var ex = await Assert.ThrowsAsync<RuleException>(() => app.WithAsync(sp => sp.GetRequiredService<ModelService>().DeleteMeasureAsync(editor, board.Workspace, board.Amount)));
        Assert.DoesNotContain("Board", string.Join("|", ex.Values), StringComparison.Ordinal);

        // the named reader edits this one and still sees only the open part of the workspace
        Assert.Equal(WorkspaceLevel.View, (await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().OpenAsync(named, board.Workspace))).Level);
        await Assert.ThrowsAsync<ForbiddenException>(() => With(x => x.DraftAsync(named, board.Workspace, board.Other)));
        await With(x => x.DraftAsync(named, board.Workspace, board.Id));
    }

    [SkippableFact]
    public async Task A_group_gives_its_people_the_dashboard_and_takes_it_with_it()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var admin = await app.PersonAsync("Admin" + Guid.NewGuid().ToString("N")[..8], AppRole.Administrator);
        var person = await board.StrangerAsync("Member");
        var group = await app.WithAsync(sp => sp.GetRequiredService<GroupService>().SaveAsync(admin, 0, new GroupForm("Kunden " + board.Id, null, [person.Id], 0)));
        await app.WithAsync(sp => sp.GetRequiredService<DashboardAccessService>().ShareAsync(board.Owner, board.Workspace, board.Id, "g" + group, WorkspaceLevel.View));
        Assert.Equal(["415"], await board.LinesAsync(person, "t1"));
        Assert.Contains(await app.WithAsync(sp => sp.GetRequiredService<RowRuleService>().ChoicesAsync(board.Owner, board.Workspace)), x => x.Key == "p" + person.Id); // a right on rows can name them
        await app.WithAsync(sp => sp.GetRequiredService<GroupService>().DeleteAsync(admin, group));
        await Assert.ThrowsAsync<NotFoundException>(() => board.LinesAsync(person, "t1"));

        // managing is not given away with a dashboard, and nobody twice
        Assert.Equal("Rule.Choose", (await Assert.ThrowsAsync<RuleException>(() => board.GiveAsync(person, WorkspaceLevel.Manage))).Key);
        await board.GiveAsync(person);
        Assert.Equal("Rule.Choose", (await Assert.ThrowsAsync<RuleException>(() => board.GiveAsync(person))).Key);
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private Task RemoveAsync(SharedBoard board, Person person) => app.WithAsync(async sp =>
    {
        var access = sp.GetRequiredService<DashboardAccessService>();
        await access.RemoveAsync(board.Owner, board.Workspace, board.Id, (await access.ListAsync(board.Owner, board.Workspace, board.Id)).Single(x => x.Detail == person.Email).Id);
    });

    private Task<T> With<T>(Func<DashboardService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<DashboardService>()));

    private static async Task<HttpStatusCode> StatusAsync(HttpClient browser, string page) => (await browser.GetAsync(new Uri(page, UriKind.Relative))).StatusCode;

    private static async Task<string> TextAsync(HttpClient browser, string page) => WebUtility.HtmlDecode(await (await browser.GetAsync(new Uri(page, UriKind.Relative))).Content.ReadAsStringAsync());
}
