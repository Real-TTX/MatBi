using System.Net;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Imports;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.People;
using MatBi.Infrastructure.Tables;
using MatBi.Infrastructure.Workspaces;
using MatBi.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Workspaces;

/// <summary>Who sees a workspace and who may do what in it.</summary>
public sealed class WorkspaceTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly WorkspaceForm Form = new("Sales", null, "#6d5df6", false, 0);

    [SkippableFact]
    public async Task Without_access_a_workspace_does_not_exist()
    {
        TestApp.Need();
        var (owner, stranger) = (await app.PersonAsync("Owner1", AppRole.Creator), await app.PersonAsync("Stranger1"));
        var id = await DoAsync(x => x.CreateAsync(owner, Form));

        Assert.Equal(WorkspaceLevel.Manage, (await DoAsync(x => x.OpenAsync(owner, id))).Level);
        Assert.Empty(await DoAsync(x => x.ListAsync(stranger)));
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => x.OpenAsync(stranger, id)));
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => x.AccessAsync(stranger, id)));
        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => x.CreateAsync(stranger, Form)));

        using var browser = await app.SignInAsync(stranger.Email);
        foreach (var page in (string[])["", "/access", "/access/new", "/settings"])
        {
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(browser, $"/w/{id}{page}"));
        }

        foreach (var page in (string[])["/workspaces/new", "/admin/people", "/admin/people/invite", "/admin/groups", "/admin/groups/new", $"/admin/people/{owner.Id}"])
        {
            Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(browser, page));
        }
    }

    [SkippableFact]
    public async Task A_group_gives_access_and_the_highest_level_counts()
    {
        TestApp.Need();
        var (admin, person) = (await app.PersonAsync("Admin2", AppRole.Administrator), await app.PersonAsync("Person2"));
        var id = await DoAsync(x => x.CreateAsync(admin, Form));
        var group = await app.WithAsync(sp => sp.GetRequiredService<GroupService>().SaveAsync(admin, 0, new GroupForm("Team2", null, [person.Id], 0)));

        await DoAsync(x => x.ShareAsync(admin, id, "g" + group, WorkspaceLevel.Edit));
        Assert.Equal(WorkspaceLevel.Edit, Assert.Single(await DoAsync(x => x.ListAsync(person))).Level);
        await DoAsync(x => x.ShareAsync(admin, id, "p" + person.Id, WorkspaceLevel.View));
        Assert.Equal(WorkspaceLevel.Edit, (await DoAsync(x => x.OpenAsync(person, id))).Level);

        var version = (await app.WithAsync(sp => sp.GetRequiredService<GroupService>().OpenAsync(admin, group))).Version;
        await app.WithAsync(sp => sp.GetRequiredService<GroupService>().SaveAsync(admin, group, new GroupForm("Team2", null, [], version)));
        Assert.Equal(WorkspaceLevel.View, (await DoAsync(x => x.OpenAsync(person, id))).Level);
    }

    [SkippableTheory]
    [InlineData(WorkspaceLevel.View)]
    [InlineData(WorkspaceLevel.Edit)]
    public async Task Only_who_manages_may_share_change_or_delete(WorkspaceLevel level)
    {
        TestApp.Need();
        var (owner, person) = (await app.PersonAsync("Owner3" + level, AppRole.Creator), await app.PersonAsync("Person3" + level));
        var id = await DoAsync(x => x.CreateAsync(owner, Form));
        await DoAsync(x => x.ShareAsync(owner, id, "p" + person.Id, level));
        var line = (await DoAsync(x => x.AccessAsync(owner, id))).Single(x => x.Name == person.Name);

        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => x.ShareAsync(person, id, "p" + owner.Id, WorkspaceLevel.View)));
        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => x.ChangeAccessAsync(person, id, line.Id, WorkspaceLevel.Manage, line.Version)));
        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => x.UnshareAsync(person, id, line.Id)));
        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => x.SaveAsync(person, id, Form)));
        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => x.DeleteAsync(person, id)));

        await DoAsync(x => x.ChangeAccessAsync(owner, id, line.Id, WorkspaceLevel.Manage, line.Version));
        await DoAsync(x => x.DeleteAsync(person, id));
        Assert.Empty(await DoAsync(x => x.ListAsync(owner)));
    }

    [SkippableFact]
    public async Task A_line_of_another_workspace_cannot_be_reached()
    {
        TestApp.Need();
        var (one, two) = (await app.PersonAsync("One4", AppRole.Creator), await app.PersonAsync("Two4", AppRole.Creator));
        var (first, second) = (await DoAsync(x => x.CreateAsync(one, Form)), await DoAsync(x => x.CreateAsync(two, Form)));
        var foreign = Assert.Single(await DoAsync(x => x.AccessAsync(two, second)));
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => x.UnshareAsync(one, first, foreign.Id)));
    }

    [SkippableFact]
    public async Task Two_people_at_the_same_workspace_do_not_overwrite_each_other()
    {
        TestApp.Need();
        var owner = await app.PersonAsync("Owner5", AppRole.Creator);
        var id = await DoAsync(x => x.CreateAsync(owner, Form));
        var version = (await DoAsync(x => x.OpenAsync(owner, id))).Version;
        await DoAsync(x => x.SaveAsync(owner, id, Form with { Name = "First", Version = version }));
        await Assert.ThrowsAsync<ConflictException>(() => DoAsync(x => x.SaveAsync(owner, id, Form with { Name = "Second", Version = version })));
        Assert.Equal("First", (await DoAsync(x => x.OpenAsync(owner, id))).Name);
    }

    [SkippableFact]
    public async Task The_page_of_a_group_shows_and_saves_its_people()
    {
        TestApp.Need();
        var (admin, one, two) = (await app.PersonAsync("Admin6", AppRole.Administrator), await app.PersonAsync("One6"), await app.PersonAsync("Two6"));
        using var browser = await app.SignInAsync(admin.Email);
        Assert.Equal(HttpStatusCode.Redirect, (await TestApp.SendAsync(browser, "/admin/groups/new", ("Name", "Team6"), ("Members", $"{one.Id},{two.Id}"))).StatusCode);

        var group = Assert.Single(await app.WithAsync(sp => sp.GetRequiredService<GroupService>().ListAsync(admin)), x => x.Name == "Team6");
        Assert.Equal([one.Id, two.Id], (await app.WithAsync(sp => sp.GetRequiredService<GroupService>().OpenAsync(admin, group.Id))).Members.Order());
        var html = await browser.GetStringAsync(new Uri($"/admin/groups/{group.Id}", UriKind.Relative));
        Assert.Matches($"name=\"Members\" value=\"({one.Id},{two.Id}|{two.Id},{one.Id})\"", html);
    }

    [SkippableFact]
    public async Task Every_page_opens_for_an_administrator()
    {
        TestApp.Need();
        var admin = await app.PersonAsync("Admin7", AppRole.Administrator);
        var id = await DoAsync(x => x.CreateAsync(admin, Form));
        var import = await app.WithAsync(sp => sp.GetRequiredService<ImportService>().FromFileAsync(admin, id, "a.csv", new MemoryStream("A;B\n1;x\n"u8.ToArray())));
        var view = await app.WithAsync(sp => sp.GetRequiredService<ImportService>().OpenAsync(admin, id, import));
        for (var i = 0; i < 100 && view.Last!.State == RunState.Running; i++)
        {
            await Task.Delay(100);
            view = await app.WithAsync(sp => sp.GetRequiredService<ImportService>().OpenAsync(admin, id, import));
        }

        var table = $"/w/{id}/tables/{view.TableId}";
        var column = (await app.WithAsync(sp => sp.GetRequiredService<TableService>().ColumnsAsync(admin, id, view.TableId)))[0].Id;
        var sum = await app.WithAsync(sp => sp.GetRequiredService<ModelService>().SaveMeasureAsync(admin, id, 0, new MeasureForm("Sum", null, MeasureKind.Sum, view.TableId, column, null, null, null, NumberFormat.Plain, 2, null, 0)));
        var tile = new DashboardTile { Id = "t1", Kind = TileKind.Number, W = 3, H = 3, Measures = [sum] };
        var board = await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().CreateAsync(admin, id, new DashboardForm("Board", null, 0), new DashboardDocument { Pages = [new DashboardPage { Id = "p1", Tiles = [tile] }] }));
        await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().PublishAsync(admin, id, board, 1));
        var dashboard = $"/w/{id}/dashboards/{board}";
        using var browser = await app.SignInAsync(admin.Email);
        foreach (var page in (string[])[$"/w/{id}/dashboards", $"/w/{id}/dashboards/add?m={sum}&n=5", $"/w/{id}/dashboards/new", dashboard, $"{dashboard}?version=draft", $"{dashboard}/edit", $"{dashboard}/settings", $"{dashboard}/versions", $"{dashboard}/data?handler=Bar&version=1", $"{dashboard}/data?handler=Rows&version=1&tile=t1", "/", "/workspaces", "/workspaces/new", $"/w/{id}/sources", $"/w/{id}/sources/new", $"/w/{id}/sources/app", $"/w/{id}/sources/drive", $"{dashboard}/drive", $"{dashboard}/home", $"/w/{id}/sources/{view.SourceId}", $"/w/{id}/imports", $"/w/{id}/imports/new/edit", $"/w/{id}/imports/new/edit?from={view.SourceId}",
            $"/w/{id}/imports/{import}", $"/w/{id}/imports/{import}/edit", $"/w/{id}/tables", $"/w/{id}/tables/file", $"/w/{id}/explore", $"/w/{id}/explore?d={column}&f={column}&fk=In&fv=1&g=pie", $"/w/{id}/explore?m=999&d=x&pk=ThisYear&o=7d", $"/w/{id}/model", $"/w/{id}/model/new", $"/w/{id}/measures", $"/w/{id}/measures/new", $"/w/{id}/rights", $"/w/{id}/rights/new", $"/w/{id}/tables/calculated/new?d={column}", $"{table}/columns/formula/new", table, $"{table}/columns", $"{table}/columns/{column}", $"{table}/settings", $"/w/{id}", $"/w/{id}/access", $"/w/{id}/access/new", $"/w/{id}/settings", "/admin/people", "/admin/people/invite", $"/admin/people/{admin.Id}",
            "/admin/groups", "/admin/groups/new", "/admin/connections", "/admin/ai", "/admin/ai/provider", "/admin/ai/log", "/admin/system", "/account", "/account/password", "/account/two-factor", "/account/sessions", "/account/drive", "/account/matai", "/about"])
        {
            Assert.True(await StatusAsync(browser, page) == HttpStatusCode.OK, page);
        }
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient browser, string page) => (await browser.GetAsync(new Uri(page, UriKind.Relative))).StatusCode;

    private Task<T> DoAsync<T>(Func<WorkspaceService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<WorkspaceService>()));

    private Task DoAsync(Func<WorkspaceService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<WorkspaceService>()));
}
