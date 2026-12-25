using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Tables;
using MatBi.Infrastructure.Workspaces;
using MatBi.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Dashboards;

/// <summary>Draft, published versions and who sees which of them.</summary>
public sealed class DashboardTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private static DashboardDocument Text(string text) => new() { Pages = [new DashboardPage { Id = "p1", Tiles = [new DashboardTile { Id = "t1", Kind = TileKind.Text, Text = text }] }] };

    private static string? TextOf(DashboardDocument document) => document.Tiles.Single().Text;

    private async Task<(Person Owner, Person Reader, long Workspace, long Id)> MakeAsync(DashboardDocument? document = null)
    {
        var (owner, reader) = (await app.PersonAsync("O" + Guid.NewGuid().ToString("N")[..8], AppRole.Creator), await app.PersonAsync("R" + Guid.NewGuid().ToString("N")[..8]));
        var workspace = await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().CreateAsync(owner, new WorkspaceForm("Boards", null, "#6d5df6", false, 0)));
        await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().ShareAsync(owner, workspace, "p" + reader.Id, WorkspaceLevel.View));
        return (owner, reader, workspace, await With(x => x.CreateAsync(owner, workspace, new DashboardForm(" Sales ", null, 0), document)));
    }

    private Task<T> With<T>(Func<DashboardService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<DashboardService>()));

    private Task With(Func<DashboardService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<DashboardService>()));

    [SkippableFact]
    public async Task People_see_the_published_version_and_never_the_draft()
    {
        TestApp.Need();
        var (owner, reader, workspace, id) = await MakeAsync(Text("one"));
        Assert.Empty(await With(x => x.ListAsync(reader, workspace)));
        await Assert.ThrowsAsync<NotFoundException>(() => With(x => x.ContentAsync(reader, workspace, id)));
        Assert.Null((await With(x => x.ContentAsync(owner, workspace, id))).Number);

        Assert.Equal(1, await With(x => x.PublishAsync(owner, workspace, id, 1)));
        Assert.Equal(2, await With(x => x.SaveDraftAsync(owner, workspace, id, Text("two"), 1)));
        var seen = await With(x => x.ContentAsync(reader, workspace, id));
        Assert.Equal(("one", 1, false, 0), (TextOf(seen.Document), seen.Number, seen.Dashboard.Changed, seen.Dashboard.Revision));
        await Assert.ThrowsAsync<NotFoundException>(() => With(x => x.ContentAsync(reader, workspace, id, "draft")));
        await Assert.ThrowsAsync<ForbiddenException>(() => With(x => x.DraftAsync(reader, workspace, id)));
        await Assert.ThrowsAsync<ForbiddenException>(() => With(x => x.VersionsAsync(reader, workspace, id)));
        await Assert.ThrowsAsync<ForbiddenException>(() => With(x => x.SaveDraftAsync(reader, workspace, id, Text("x"), 2)));
        await Assert.ThrowsAsync<ForbiddenException>(() => With(x => x.PublishAsync(reader, workspace, id, 2)));
        Assert.True(Assert.Single(await With(x => x.ListAsync(owner, workspace))).Changed);
        Assert.Equal("two", TextOf((await With(x => x.ContentAsync(owner, workspace, id, "draft"))).Document));

        Assert.Equal(2, await With(x => x.PublishAsync(owner, workspace, id, 2)));
        Assert.Equal(2, await With(x => x.PublishAsync(owner, workspace, id, 2))); // nothing new to publish
        Assert.Equal("two", TextOf((await With(x => x.ContentAsync(reader, workspace, id))).Document));
        await Assert.ThrowsAsync<ConflictException>(() => With(x => x.ContentAsync(reader, workspace, id, "1"))); // the page asks for the new one
        Assert.Equal("one", TextOf((await With(x => x.ContentAsync(owner, workspace, id, "1"))).Document));

        var stranger = await app.PersonAsync("S" + Guid.NewGuid().ToString("N")[..8]);
        await Assert.ThrowsAsync<NotFoundException>(() => With(x => x.ContentAsync(stranger, workspace, id)));
        Assert.Empty(await With(x => x.HomeAsync(stranger)));
    }

    [SkippableFact]
    public async Task Nothing_is_overwritten_in_silence()
    {
        TestApp.Need();
        var (owner, _, workspace, id) = await MakeAsync(Text("one"));
        Assert.Equal(2, await With(x => x.SaveDraftAsync(owner, workspace, id, Text("two"), 1)));
        await Assert.ThrowsAsync<ConflictException>(() => With(x => x.SaveDraftAsync(owner, workspace, id, Text("other"), 1)));
        Assert.Equal(2, await With(x => x.SaveDraftAsync(owner, workspace, id, Text("two"), 1))); // the same once more, because the answer was lost
        Assert.Equal(2, await With(x => x.SaveDraftAsync(owner, workspace, id, Text("two"), 2)));
        await Assert.ThrowsAsync<ConflictException>(() => With(x => x.SaveDraftAsync(owner, workspace, id, Text("ahead"), 7)));
        await Assert.ThrowsAsync<ConflictException>(() => With(x => x.PublishAsync(owner, workspace, id, 1)));
        Assert.Equal("two", TextOf((await With(x => x.DraftAsync(owner, workspace, id))).Document));

        // name and description have a version of their own
        var version = (await With(x => x.OpenAsync(owner, workspace, id))).Version;
        await With(x => x.SaveDraftAsync(owner, workspace, id, Text("three"), 2));
        await With(x => x.SaveAsync(owner, workspace, id, new DashboardForm("Figures", "All", version)));
        await Assert.ThrowsAsync<ConflictException>(() => With(x => x.SaveAsync(owner, workspace, id, new DashboardForm("Other", null, version))));
        Assert.Equal(("Figures", "All", 3), await With(async x => (await x.OpenAsync(owner, workspace, id)) is var now ? (now.Name, now.Description, now.Revision) : default));
    }

    [SkippableFact]
    public async Task Versions_can_be_read_restored_and_thrown_away()
    {
        TestApp.Need();
        var (owner, reader, workspace, id) = await MakeAsync(Text("one"));
        Assert.Equal("Dashboard.NotPublished", (await Assert.ThrowsAsync<RuleException>(() => With(x => x.DiscardAsync(owner, workspace, id, 1)))).Key);
        await With(x => x.PublishAsync(owner, workspace, id, 1));
        await With(x => x.SaveDraftAsync(owner, workspace, id, Text("two"), 1));
        await With(x => x.PublishAsync(owner, workspace, id, 2));
        await With(x => x.SaveDraftAsync(owner, workspace, id, Text("three"), 2));

        await Assert.ThrowsAsync<ConflictException>(() => With(x => x.DiscardAsync(owner, workspace, id, 2)));
        await With(x => x.DiscardAsync(owner, workspace, id, 3));
        var draft = await With(x => x.DraftAsync(owner, workspace, id));
        Assert.Equal(("two", 4, false), (TextOf(draft.Document), draft.Dashboard.Revision, draft.Dashboard.Changed));

        await With(x => x.RestoreAsync(owner, workspace, id, 1, 4));
        draft = await With(x => x.DraftAsync(owner, workspace, id));
        Assert.Equal(("one", 5, true), (TextOf(draft.Document), draft.Dashboard.Revision, draft.Dashboard.Changed));
        Assert.Equal("two", TextOf((await With(x => x.ContentAsync(reader, workspace, id))).Document));
        Assert.Equal(3, await With(x => x.PublishAsync(owner, workspace, id, 5)));
        Assert.Equal(["3 True 1", "2 False 1", "1 False 1"], (await With(x => x.VersionsAsync(owner, workspace, id))).Select(x => $"{x.Number} {x.Current} {x.Tiles}"));
        await Assert.ThrowsAsync<NotFoundException>(() => With(x => x.RestoreAsync(owner, workspace, id, 99, 5)));
    }

    [SkippableFact]
    public async Task Favourites_copies_and_deleting()
    {
        TestApp.Need();
        var (owner, reader, workspace, id) = await MakeAsync(Text("one"));
        await Assert.ThrowsAsync<NotFoundException>(() => With(x => x.FavouriteAsync(reader, workspace, id, true)));
        await With(x => x.PublishAsync(owner, workspace, id, 1));
        await With(x => x.FavouriteAsync(reader, workspace, id, true));
        await With(x => x.FavouriteAsync(reader, workspace, id, true));
        Assert.True(Assert.Single(await With(x => x.HomeAsync(reader))).Favourite);
        Assert.False(Assert.Single(await With(x => x.HomeAsync(owner))).Favourite);
        await With(x => x.FavouriteAsync(reader, workspace, id, false));
        Assert.False(Assert.Single(await With(x => x.ListAsync(reader, workspace))).Favourite);

        var copy = await With(x => x.DuplicateAsync(owner, workspace, id, name => name + " 2"));
        var view = await With(x => x.ContentAsync(owner, workspace, copy));
        Assert.Equal(("Sales 2", (int?)null, "one"), (view.Dashboard.Name, view.Dashboard.Published, TextOf(view.Document)));
        Assert.Equal("Sales", Assert.Single(await With(x => x.ListAsync(owner, workspace, "SALES ")) is var both ? both.Where(x => x.Published is not null) : []).Name);

        await Assert.ThrowsAsync<ForbiddenException>(() => With(x => x.DeleteAsync(reader, workspace, id)));
        await With(x => x.DeleteAsync(owner, workspace, id));
        await Assert.ThrowsAsync<NotFoundException>(() => With(x => x.OpenAsync(owner, workspace, id)));
        await Assert.ThrowsAsync<NotFoundException>(() => With(x => x.OpenAsync(owner, workspace + 1_000_000, copy)));
    }

    [SkippableFact]
    public async Task Only_finished_dashboards_are_published()
    {
        TestApp.Need();
        var (owner, _, workspace, id) = await MakeAsync();
        Assert.Equal("Dashboard.NoTiles", (await Assert.ThrowsAsync<RuleException>(() => With(x => x.PublishAsync(owner, workspace, id, 1)))).Key);
        async Task<(string, string?)> Refused(DashboardTile tile, DashboardFilter? filter = null)
        {
            var revision = (await With(x => x.OpenAsync(owner, workspace, id))).Revision;
            revision = await With(x => x.SaveDraftAsync(owner, workspace, id, Text("x") with { Pages = [new DashboardPage { Id = "p1", Tiles = [tile] }], Filters = filter is null ? [] : [filter] }, revision));
            var error = await Assert.ThrowsAsync<RuleException>(() => With(x => x.PublishAsync(owner, workspace, id, revision)));
            return (error.Key, error.Field);
        }

        Assert.Equal(("Dashboard.Unfinished", "t7"), await Refused(new DashboardTile { Id = "t7", Kind = TileKind.Bar }));
        Assert.Equal(("Dashboard.Unfinished", "t8"), await Refused(new DashboardTile { Id = "t8", Kind = TileKind.Number, Measures = [999_999] })); // unknown here
        Assert.Equal(("Dashboard.Unfinished", "t9"), await Refused(new DashboardTile { Id = "t9", Kind = TileKind.Image, Image = 999_999 }));
        Assert.Equal(("Dashboard.UnfinishedFilter", "f1"), await Refused(new DashboardTile { Id = "t1", Kind = TileKind.Text, Text = "x" }, new DashboardFilter { Id = "f1", Kind = FilterControl.List, Column = 999_999 }));
    }

    [SkippableFact]
    public async Task What_a_dashboard_needs_cannot_be_deleted()
    {
        TestApp.Need();
        var world = await SalesWorld.MakeAsync(app);
        var (owner, workspace, sum, day, amount) = (world.Owner, world.Workspace, await world.MeasureAsync("Total", MeasureKind.Sum, "Sales.Betrag"), await world.ColumnAsync("Calendar.Date"), await world.ColumnAsync("Sales.Menge"));
        var document = new DashboardDocument
        {
            Pages = [new DashboardPage { Id = "p1", Tiles = [new DashboardTile { Id = "t1", Kind = TileKind.Number, Measures = [sum] }] }], Filters = [new DashboardFilter { Id = "f1", Kind = FilterControl.Range, Column = amount }],
        };
        var id = await With(x => x.CreateAsync(owner, workspace, new DashboardForm("Board", null, 0), document));
        await With(x => x.PublishAsync(owner, workspace, id, 1));
        await With(x => x.SaveDraftAsync(owner, workspace, id, Text("empty"), 1)); // the published version still needs it

        var error = await Assert.ThrowsAsync<RuleException>(() => app.WithAsync(sp => sp.GetRequiredService<ModelService>().DeleteMeasureAsync(owner, workspace, sum)));
        Assert.Equal(("Rule.InUse", "Board"), (error.Key, error.Values.Single()));
        Assert.Equal(amount, (await app.WithAsync(async sp => await sp.GetRequiredService<MatBiDbContext>().DataColumns.SingleAsync(x => x.Id == amount))).Id);
        Assert.Equal("Board", await app.WithAsync(sp => DashboardService.UserOfAsync(sp.GetRequiredService<MatBiDbContext>(), workspace, [amount], [], default)));
        Assert.Null(await app.WithAsync(sp => DashboardService.UserOfAsync(sp.GetRequiredService<MatBiDbContext>(), workspace, [day], [], default)));

        await With(x => x.PublishAsync(owner, workspace, id, 2));
        await app.WithAsync(sp => sp.GetRequiredService<ModelService>().DeleteMeasureAsync(owner, workspace, sum));
    }

    [SkippableFact]
    public async Task Pictures_are_checked_and_shown_only_with_their_tile()
    {
        TestApp.Need();
        var (owner, reader, workspace, id) = await MakeAsync(Text("one"));
        Task<long> Add(byte[] bytes, Person? who = null) => With(x => x.AddImageAsync(who ?? owner, workspace, id, "logo.png", new MemoryStream(bytes)));
        Assert.Equal("Dashboard.ImageKind", (await Assert.ThrowsAsync<RuleException>(() => Add("<svg onload='x'/>"u8.ToArray()))).Key);
        Assert.Equal("Dashboard.ImageKind", (await Assert.ThrowsAsync<RuleException>(() => Add([]))).Key);
        Assert.Equal("Dashboard.ImageSize", (await Assert.ThrowsAsync<RuleException>(() => Add([.. Png, .. new byte[DashboardService.LargestImage]]))).Key);
        await Assert.ThrowsAsync<NotFoundException>(() => Add(Png, reader)); // not published yet

        var (image, unused) = (await Add(Png), await Add(Png));
        var tile = new DashboardTile { Id = "t1", Kind = TileKind.Image, Image = image };
        await With(x => x.SaveDraftAsync(owner, workspace, id, Text("") with { Pages = [new DashboardPage { Id = "p1", Tiles = [tile] }] }, 1));
        await With(x => x.PublishAsync(owner, workspace, id, 2));
        Assert.Equal("image/png", (await With(x => x.ImageAsync(reader, workspace, id, null, "t1"))).Type);
        await Assert.ThrowsAsync<NotFoundException>(() => With(x => x.ImageAsync(reader, workspace, id, null, "t2")));
        await Assert.ThrowsAsync<ForbiddenException>(() => With(x => x.ImageAsync(reader, workspace, id, unused)));

        // a picture of another workspace is not found, also when the document names it
        var other = await MakeAsync(Text("") with { Pages = [new DashboardPage { Id = "p1", Tiles = [tile] }] });
        await Assert.ThrowsAsync<NotFoundException>(() => With(x => x.ImageAsync(other.Owner, other.Workspace, other.Id, "draft", "t1")));

        await app.WithAsync(sp => DashboardService.CleanImagesAsync(sp.GetRequiredService<MatBiDbContext>(), DateTime.UtcNow.AddDays(-1), default));
        await With(x => x.ImageAsync(owner, workspace, id, unused));
        await app.WithAsync(sp => DashboardService.CleanImagesAsync(sp.GetRequiredService<MatBiDbContext>(), DateTime.UtcNow.AddMinutes(1), default));
        await With(x => x.ImageAsync(owner, workspace, id, image));
        await Assert.ThrowsAsync<NotFoundException>(() => With(x => x.ImageAsync(owner, workspace, id, unused)));
    }
}
