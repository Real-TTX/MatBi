using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Alarms;
using MatBi.Core.Common;
using MatBi.Core.Data;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Alarms;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Loading;
using MatBi.Infrastructure.Notices;
using MatBi.Infrastructure.Tables;
using MatBi.Infrastructure.Workspaces;
using MatBi.Tests.Support;
using MatBi.Web.Platform;
using MatPlatform;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Dashboards;

/// <summary>Key figures on a start page and alarms in the notification centre of MatOS: everybody sees only what they may see.</summary>
public sealed class HomeTests(HomeApp app) : IClassFixture<HomeApp>
{
    [SkippableFact]
    public async Task Everybody_has_their_own_numbers_on_the_start_page()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var nora = await board.StrangerAsync("Nora"); // only the dashboard is shared with her
        await board.GiveAsync(nora);
        await board.LimitAsync(nora, "Nord");
        await SaveAsync(board, nora, ["t1", ""], null);
        await SaveAsync(board, board.Owner, ["t1"], null);

        Assert.Equal([("Gesamt", 415m)], (await MineAsync(board.Owner)).Select(x => (x.Tile!.Title!, (decimal)x.Data!.Result!.Rows[0].Values[0]!)));
        var hers = await MineAsync(nora);
        Assert.Equal(318m, hers[0].Data!.Result!.Rows[0].Values[0]);
        Assert.Null(hers[1].Tile);
        var page = await (await app.SignInAsync(nora.Email)).GetStringAsync(new Uri("/", UriKind.Relative));
        Assert.Contains("318", page, StringComparison.Ordinal);
        Assert.DoesNotContain("415", page, StringComparison.Ordinal);

        // another right on rows is another number at once, and a dashboard that is taken away is gone at once
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().RowRules.Where(x => x.AccountId == nora.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.Values, ["Süd"])));
        Assert.Equal(97m, (await MineAsync(nora))[0].Data!.Result!.Rows[0].Values[0]);
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().DashboardAccess.Where(x => x.AccountId == nora.Id).ExecuteDeleteAsync());
        Assert.Empty(await MineAsync(nora));

        // a shell gets them with the token of the person and never with the key alone
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Accounts.Where(x => x.Id == board.Owner.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.IdentitySubject, "sub-home")));
        var line = Assert.Single(await WidgetAsync("mine", "sub-home"));
        Assert.Equal(("Gesamt", "ok", $"/w/{board.Workspace}/dashboards/{board.Id}"), (line.Title, line.Level, line.Url));
        Assert.StartsWith("415", line.Subtitle, StringComparison.Ordinal);
        Assert.Empty(await WidgetAsync("mine", "sub-nobody"));
        using var shell = app.Browser();
        shell.DefaultRequestHeaders.Add("X-Api-Key", TestApp.ApiKey);
        Assert.Empty((await shell.GetFromJsonAsync<JsonElement>("/api/widgets/mine")).GetProperty("items").EnumerateArray());
    }

    [SkippableFact]
    public async Task Everybody_in_MatOS_sees_only_what_does_not_depend_on_who_looks()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var viewer = await board.StrangerAsync("Vera");
        await board.GiveAsync(viewer);
        await Assert.ThrowsAsync<ForbiddenException>(() => SaveAsync(board, viewer, [], ["t1"]));
        await Assert.ThrowsAsync<NotFoundException>(async () => await SaveAsync(board, await board.StrangerAsync("Otto"), ["t1"], null));
        foreach (var wrong in new[] { "t2", "t99" }) // bars are not one number
        {
            Assert.Equal("Rule.Choose", (await Assert.ThrowsAsync<RuleException>(() => SaveAsync(board, board.Owner, [], [wrong]))).Key);
        }

        await SaveAsync(board, board.Owner, [], ["t1"]);
        var there = (await EveryoneAsync()).Single(x => x.Dashboard == board.Id);
        Assert.Equal(415m, there.Data!.Result!.Rows[0].Values[0]);
        using var shell = app.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await shell.GetAsync(new Uri("/api/widgets/numbers", UriKind.Relative))).StatusCode);
        shell.DefaultRequestHeaders.Add("X-Api-Key", TestApp.ApiKey);
        Assert.Contains("415", await shell.GetStringAsync(new Uri("/api/widgets/numbers", UriKind.Relative)), StringComparison.Ordinal);

        // with a rule on rows the number is another one for everybody: it says so, at once, and shows neither the whole nor 0
        await board.LimitAsync(viewer, "Nord");
        Assert.Equal("Home.Limited", (await EveryoneAsync()).Single(x => x.Dashboard == board.Id).Problem!.Key);
        shell.DefaultRequestHeaders.AcceptLanguage.ParseAdd("de");
        var line = (await shell.GetFromJsonAsync<JsonElement>("/api/widgets/numbers")).GetProperty("items").EnumerateArray().Single(x => x.GetProperty("url").GetString()!.EndsWith("/" + board.Id, StringComparison.Ordinal));
        Assert.Equal(("warn", "Diese Zahl hängt von den Rechten auf Zeilen ab und steht nur in MatBi."), (line.GetProperty("level").GetString(), line.GetProperty("subtitle").GetString()));

        // deleted: nothing is left
        await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().DeleteAsync(board.Owner, board.Workspace, board.Id));
        Assert.DoesNotContain(await EveryoneAsync(), x => x.Dashboard == board.Id);
    }

    [SkippableFact]
    public async Task A_number_that_cannot_be_loaded_says_so()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        await SaveAsync(board, board.Owner, ["t1"], ["t1"]);
        await app.WithAsync(async sp =>
        {
            var db = sp.GetRequiredService<MatBiDbContext>();
            var table = await db.DataTables.Where(x => x.WorkspaceId == board.Workspace && x.Name == "Sales").Select(x => x.Physical).SingleAsync();
            var connection = (Npgsql.NpgsqlConnection)db.Database.GetDbConnection();
            await connection.OpenAsync();
            await TableStore.RunAsync(connection, "drop table " + TableStore.Table(table!) + " cascade", CancellationToken.None);
        });
        Assert.Equal("Query.Failed", (await EveryoneAsync()).Single(x => x.Dashboard == board.Id).Problem!.Key);
        var line = Assert.Single(await MineAsync(board.Owner));
        Assert.NotNull(line.Problem);
        Assert.Null(line.Data?.Result);
        var words = Web.Infrastructure.HomeWords.Of(line);
        Assert.Equal((true, null), (words.Failed, words.Value));
        Assert.False(string.IsNullOrEmpty(words.More));
        Assert.Contains("This cannot be calculated.", await (await app.SignInAsync(board.Owner.Email)).GetStringAsync(new Uri("/", UriKind.Relative)), StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task An_alarm_goes_to_the_centre_of_MatOS_for_each_person_with_their_own_number()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var nora = await MemberAsync(board, "Nora");
        await board.LimitAsync(nora, "Nord");
        var id = await app.WithAsync(sp => sp.GetRequiredService<AlarmService>().SaveAsync(board.Owner, board.Workspace, 0,
            new AlarmForm("Umsatz hoch", new DataQuery { Measures = [board.Amount] }, AlarmRule.Above, 300, true, Plan.ByHand, null, null, ["p" + board.Owner.Id, "p" + nora.Id], 0)));
        Assert.True(await app.WithAsync(sp => sp.GetRequiredService<AlarmService>().CanTellAsync()));
        await LookAsync();
        Assert.DoesNotContain("318", await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Notices.Select(x => x.Content).FirstOrDefaultAsync()) ?? "", StringComparison.Ordinal); // it lies there encrypted
        await SendAsync();
        var hers = Assert.Single(app.Notices, x => x["to"] == nora.Email);
        Assert.Equal(("http://matos.test:8080/api/notify", "Bearer notify-token"), (hers.Path, hers.Token));
        Assert.Equal(("Alarm: Umsatz hoch", "warning", "person", $"https://bi.example.com/w/{board.Workspace}/alarms/{id}"), (hers["title"], hers["severity"], hers["audience"], hers["link"]));
        Assert.Equal($"alarm-{id}-{nora.Id}", hers["key"]);
        Assert.Contains("318.00", hers["text"], StringComparison.Ordinal);
        Assert.DoesNotContain(app.Notices, x => x["to"] == nora.Email && x["text"]!.Contains("415", StringComparison.Ordinal));
        Assert.Contains("415.00", Assert.Single(app.Notices, x => x["to"] == board.Owner.Email)["text"], StringComparison.Ordinal);
        await LookAsync();
        await SendAsync();
        Assert.Equal(2, app.Notices.Count); // still so is no news

        // over: the same key, and only that
        await board.Sales.ReloadAsync("Sales", "Datum;KundeNr;Betrag;Menge\n2026-01-10;10;50;1\n2026-01-20;11;400;1\n");
        await LookAsync();
        await SendAsync();
        var over = app.Notices.Last();
        Assert.Equal((3, "http://matos.test:8080/api/notify/resolve", hers["key"], null), (app.Notices.Count, over.Path, over["key"], over["text"]));

        // the centre does not answer: later again, and what is newer replaces what was not told
        app.Answer = HttpStatusCode.ServiceUnavailable;
        await app.WithAsync(sp => sp.GetRequiredService<AlarmService>().DeleteAsync(board.Owner, board.Workspace, id));
        await SendAsync();
        var waiting = await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Notices.AsNoTracking().SingleAsync());
        Assert.Equal((1, true), (waiting.Attempts, waiting.Over));
        app.Answer = HttpStatusCode.Accepted;
        await SendAsync();
        Assert.Equal(4, app.Notices.Count); // not before its time
        app.Clock.Ahead += TimeSpan.FromMinutes(2);
        await SendAsync();
        Assert.Equal((5, 0), (app.Notices.Count, await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Notices.CountAsync())));
    }

    private async Task<Person> MemberAsync(SharedBoard board, string name)
    {
        var person = await board.StrangerAsync(name);
        await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().ShareAsync(board.Owner, board.Workspace, "p" + person.Id, WorkspaceLevel.View));
        return person;
    }

    private Task SaveAsync(SharedBoard board, Person person, string[] mine, string[]? everyone) => app.WithAsync(sp => sp.GetRequiredService<HomeService>().SaveAsync(person, board.Workspace, board.Id, mine, everyone));

    private Task<IReadOnlyList<HomeLine>> MineAsync(Person person) => app.WithAsync(sp => sp.GetRequiredService<HomeService>().MineAsync(person));

    private Task<IReadOnlyList<HomeLine>> EveryoneAsync() => app.WithAsync(sp => sp.GetRequiredService<HomeService>().EveryoneAsync());

    private Task<IReadOnlyList<MatWidgetItem>> WidgetAsync(string id, string caller) => app.WithAsync(async sp =>
        (await sp.GetRequiredService<IMatPlatformWidgets>().GetWidgetAsync(id, new MatPlatformCall(new DefaultHttpContext(), "en", caller), CancellationToken.None))!);

    private Task LookAsync() => app.Factory.Services.GetRequiredService<AlarmWorker>().CheckDueAsync(CancellationToken.None);

    /// <summary>What the worker does every five seconds.</summary>
    private async Task SendAsync()
    {
        while (await app.Factory.Services.GetRequiredService<NoticeWorker>().SendNextAsync(CancellationToken.None))
        {
        }
    }
}
