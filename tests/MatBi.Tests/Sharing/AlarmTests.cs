using System.Net;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Alarms;
using MatBi.Core.Data;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Alarms;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Tables;
using MatBi.Infrastructure.Workspaces;
using MatBi.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Sharing;

/// <summary>Alarms: everybody with their own numbers, one mail when it begins and one when it is over.</summary>
public sealed class AlarmTests(MailApp app) : IClassFixture<MailApp>
{
    private const string Head = "Datum;KundeNr;Betrag;Menge\n";

    [SkippableFact]
    public async Task Everybody_hears_once_when_it_begins_and_once_when_it_is_over()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var (nord, süd) = (await MemberAsync(board, "Nora"), await MemberAsync(board, "Sven"));
        await board.LimitAsync(nord, "Nord");
        await app.WithAsync(sp => sp.GetRequiredService<RowRuleService>().SaveAsync(board.Owner, board.Workspace, 0, new RowRuleForm(board.Region, "p" + süd.Id, ["Süd"], 0)));
        var id = await SaveAsync(board, Form(board, "Umsatz hoch", board.Owner, nord, süd));
        await LookAsync();

        // all sales are 415, those of Nord 318 and those of Süd 97
        var mine = Assert.Single(await app.Smtp.WaitAsync(nord.Email));
        Assert.Equal("Alarm: Umsatz hoch", mine.Subject);
        Assert.Contains("Umsatz: 318.00. That is above the limit of 300.", mine.TextBody, StringComparison.Ordinal);
        Assert.Contains($"https://bi.example.com/w/{board.Workspace}/alarms/{id}", mine.HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain("415", mine.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("415.00", Assert.Single(await app.Smtp.WaitAsync(board.Owner.Email)).TextBody, StringComparison.Ordinal);
        Assert.Equal((false, 97m), (await MineAsync(board, id, süd)) is { } calm ? (calm.Active, calm.Value) : default);

        // looking again says nothing new
        await DoAsync(x => x.LookAsync(board.Owner, board.Workspace, id));
        await LookAsync();

        // new data: over for one, the beginning for the other, nothing new for the third
        await board.Sales.ReloadAsync("Sales", Head + "2026-01-10;10;50;1\n2026-01-20;11;400;1\n");
        await LookAsync();
        var over = (await app.Smtp.WaitAsync(nord.Email, 2))[1];
        Assert.Equal("Alarm over: Umsatz hoch", over.Subject);
        Assert.Contains("Umsatz: 50.00. That is no longer above the limit of 300.", over.TextBody, StringComparison.Ordinal);
        Assert.Contains("400.00", Assert.Single(await app.Smtp.WaitAsync(süd.Email)).TextBody, StringComparison.Ordinal);

        // no rows are no number, and no number is neither high nor low
        await board.Sales.ReloadAsync("Sales", Head + "2026-01-10;10;50;1\n");
        await LookAsync();
        var gone = (await MineAsync(board, id, süd))!;
        Assert.Equal((true, null), (gone.Active, gone.Value));
        await app.Smtp.WaitAsync(board.Owner.Email, 2);
        Assert.Single(app.Smtp.To(süd.Email));
        Assert.Equal(2, app.Smtp.To(nord.Email).Count);

        Assert.Equal([(false, 50m), (true, 318m)], (await EventsAsync(board, id, nord)).Select(x => (x.Active, x.Value!.Value)));
        Assert.Equal([(true, 400m)], (await EventsAsync(board, id, süd)).Select(x => (x.Active, x.Value!.Value)));
        Assert.Equal(id, Assert.Single(await DoAsync(x => x.ActiveAsync(süd))).Id);
        Assert.Empty(await DoAsync(x => x.ActiveAsync(nord)));
    }

    [SkippableFact]
    public async Task In_the_quiet_hours_no_mail_goes_out_and_afterwards_only_what_still_holds()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var me = await MemberAsync(board, "Ruth");
        try
        {
            app.Clock.Set("2027-03-27T21:30:00Z"); // half past ten in Berlin, in the night the clock goes forward
            var (night, plan) = (Form(board, "Nachts", me), new Plan(Schedule.Minutes, 60));
            var id = await SaveAsync(board, night with { QuietFrom = new TimeOnly(22, 0), QuietTo = new TimeOnly(7, 0), Plan = plan });
            await LookAsync();
            Assert.True((await MineAsync(board, id, me))!.Active); // the app says it at once
            app.Clock.Set("2027-03-28T04:58:00Z");
            await LookAsync();
            Assert.Empty(app.Smtp.To(me.Email));
            app.Clock.Set("2027-03-28T05:00:10Z"); // seven o'clock in summer time
            await LookAsync();
            Assert.Contains("415.00", Assert.Single(await app.Smtp.WaitAsync(me.Email)).TextBody, StringComparison.Ordinal);

            // over and back again within one night: nothing to tell in the morning
            app.Clock.Set("2027-03-28T22:00:00Z");
            await board.Sales.ReloadAsync("Sales", Head + "2026-01-10;10;50;1\n");
            await LookAsync();
            await board.Sales.ReloadAsync("Sales", Head + "2026-01-10;10;500;1\n");
            await LookAsync();
            app.Clock.Set("2027-03-29T05:00:10Z");
            await LookAsync();
            Assert.Equal([true, false, true], (await EventsAsync(board, id, me)).Select(x => x.Active));

            // the plan looks without new data, and a pause stops it
            await DoAsync(x => x.PauseAsync(board.Owner, board.Workspace, id, true));
            app.Clock.Set("2027-03-29T12:00:00Z");
            await LookAsync();
            var paused = await OpenAsync(board, id);
            Assert.Equal((true, null, false), (paused.Paused, paused.NextRunAt, paused.Due));
            Assert.True(paused.CheckedAt < new DateTime(2027, 3, 29, 6, 0, 0, DateTimeKind.Utc));
            await DoAsync(x => x.PauseAsync(board.Owner, board.Workspace, id, false));
            Assert.Equal(DateTime.SpecifyKind(new DateTime(2027, 3, 29, 13, 0, 0), DateTimeKind.Utc), (await OpenAsync(board, id)).NextRunAt!.Value, TimeSpan.FromSeconds(30));
            await LookAsync();
            app.Clock.Set("2027-03-29T13:01:00Z");
            await LookAsync();
            Assert.Equal(DateTime.SpecifyKind(new DateTime(2027, 3, 29, 13, 1, 0), DateTimeKind.Utc), (await OpenAsync(board, id)).CheckedAt!.Value, TimeSpan.FromSeconds(30));
            Assert.Single(app.Smtp.To(me.Email));
        }
        finally
        {
            app.Clock.Ahead = TimeSpan.Zero;
        }
    }

    [SkippableFact]
    public async Task A_change_is_measured_against_the_period_before_and_never_against_nothing()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        try
        {
            app.Clock.Set("2026-04-10T10:00:00Z");
            var last = new DataQuery { Measures = [board.Amount], Period = new QueryPeriod(board.Day, PeriodKind.LastQuarter), Compare = Compare.PreviousYear };
            var rises = await SaveAsync(board, Form(board, "Anstieg", board.Owner) with { Query = last, Rule = AlarmRule.RisesBy, Limit = 100 });
            await LookAsync();
            Assert.Contains("Umsatz: 165.00, 70.00 before. That is 135.7% more, the limit is 100%.", Assert.Single(await app.Smtp.WaitAsync(board.Owner.Email)).TextBody, StringComparison.Ordinal);
            Assert.Equal((165m, 70m), await MineAsync(board, rises, board.Owner) is { } state ? (state.Value, state.Before) : default);

            // March against February, in which nothing was sold
            var month = await SaveAsync(board, Form(board, "Monat", board.Owner) with { Query = last with { Period = new QueryPeriod(board.Day, PeriodKind.LastMonth), Compare = Compare.PreviousPeriod }, Rule = AlarmRule.RisesBy, Limit = 1 });
            await LookAsync();
            Assert.Equal((false, 132m, null), await MineAsync(board, month, board.Owner) is { } none ? (none.Active, none.Value, none.Before) : default);
            Assert.Single(app.Smtp.To(board.Owner.Email));
        }
        finally
        {
            app.Clock.Ahead = TimeSpan.Zero;
        }
    }

    [SkippableFact]
    public async Task Rights_decide_who_sets_it_up_and_who_sees_what()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var (viewer, other, stranger, editor) = (await MemberAsync(board, "Vera"), await MemberAsync(board, "Olga"), await board.StrangerAsync("Otto"), await MemberAsync(board, "Edda", WorkspaceLevel.Edit));
        await board.GiveAsync(stranger); // a dashboard alone shows no measures
        var form = Form(board, "Nur Süd", viewer, editor) with { Query = new DataQuery { Measures = [board.Amount], Filters = [new QueryFilter(board.Region, FilterKind.In, ["Süd"])] }, Limit = 50 };
        await Assert.ThrowsAsync<ForbiddenException>(() => SaveAsync(board, form, viewer));
        await Assert.ThrowsAsync<NotFoundException>(() => SaveAsync(board, form, stranger));
        foreach (var (key, wrong) in new (string, AlarmForm)[]
        {
            ("Rule.Choose", form with { Who = ["p" + stranger.Id] }), ("Report.Nobody", form with { Who = [] }), ("Alarm.NoLimit", form with { Limit = null }), ("Rule.Choose", form with { Query = new DataQuery() }),
            ("Alarm.NeedsPeriod", form with { Rule = AlarmRule.RisesBy }), ("Alarm.NoChange", form with { Rule = AlarmRule.FallsBy, Limit = -5 }), ("Alarm.Never", form with { AfterData = false }),
            ("Alarm.QuietEnd", form with { QuietFrom = new TimeOnly(22, 0) }), ("Query.Unknown", form with { Query = new DataQuery { Measures = [987654321] } }), ("Rule.Minutes", form with { Plan = new Plan(Schedule.Minutes, 1) }),
        })
        {
            Assert.Equal(key, (await Assert.ThrowsAsync<RuleException>(() => SaveAsync(board, wrong))).Key);
        }

        var id = await SaveAsync(board, form, editor);
        await LookAsync();
        Assert.Contains("97.00", Assert.Single(await app.Smtp.WaitAsync(viewer.Email)).TextBody, StringComparison.Ordinal);
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => x.OpenAsync(other, board.Workspace, id))); // not on the list
        Assert.Empty(await DoAsync(x => x.ListAsync(other, board.Workspace)));
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => x.ListAsync(stranger, board.Workspace)));
        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => x.DeleteAsync(viewer, board.Workspace, id)));
        var seen = await (await app.SignInAsync(viewer.Email)).GetStringAsync(new Uri($"/w/{board.Workspace}/alarms/{id}", UriKind.Relative));
        Assert.Contains("97.00", seen, StringComparison.Ordinal);
        Assert.DoesNotContain("Süd<", seen.Replace("Nur Süd", "", StringComparison.Ordinal), StringComparison.Ordinal); // the filter may hold a value they have no right to
        Assert.DoesNotContain(editor.Name, seen, StringComparison.Ordinal);

        // what it needs cannot be taken away
        Assert.Equal("Rule.InUse", (await Assert.ThrowsAsync<RuleException>(() => app.WithAsync(sp => sp.GetRequiredService<ModelService>().DeleteMeasureAsync(board.Owner, board.Workspace, board.Amount)))).Key);

        // whoever loses the workspace hears nothing any more, not even that it is over
        await app.WithAsync(sp => sp.GetRequiredService<Infrastructure.Data.MatBiDbContext>().WorkspaceAccess.Where(x => x.WorkspaceId == board.Workspace && x.AccountId == viewer.Id).ExecuteDeleteAsync());
        await board.Sales.ReloadAsync("Sales", Head + "2026-01-20;11;5;1\n");
        await LookAsync();
        await app.Smtp.WaitAsync(editor.Email, 2);
        Assert.Single(app.Smtp.To(viewer.Email));
        Assert.Empty(await DoAsync(x => x.ActiveAsync(viewer)));
    }

    [SkippableFact]
    public async Task An_alarm_that_can_no_longer_check_says_so_once_to_whoever_set_it_up()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var me = await MemberAsync(board, "Mara");
        var id = await SaveAsync(board, Form(board, "Nord", me) with { Query = new DataQuery { Measures = [board.Amount], Filters = [new QueryFilter(board.Region, FilterKind.In, ["Nord"])] } });
        await LookAsync();
        await app.Smtp.WaitAsync(me.Email);
        for (var i = 0; i < 2; i++)
        {
            await board.Sales.ReloadAsync("Regions", "Nr;Name\n1;Nord\n1;West\n");
            await LookAsync();
        }

        Assert.NotNull((await OpenAsync(board, id)).Problem);
        Assert.True((await MineAsync(board, id, me))!.Active); // it stays as it was
        Assert.Equal("Alarm cannot check", Assert.Single(await app.Smtp.WaitAsync(board.Owner.Email)).Subject);
        Assert.Single(app.Smtp.To(me.Email));
        await board.Sales.ReloadAsync("Regions", SalesWorld.Regions);
        await LookAsync();
        Assert.Null((await OpenAsync(board, id)).Problem);
        Assert.Single(app.Smtp.To(me.Email));
    }

    [SkippableFact]
    public async Task The_form_keeps_what_is_chosen()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var browser = await app.SignInAsync(board.Owner.Email);
        var home = $"/w/{board.Workspace}/alarms";
        Assert.Contains("value=\"Umsatz\"", await browser.GetStringAsync(new Uri($"{home}/new/edit?m={board.Amount}&pk=ThisYear", UriKind.Relative)), StringComparison.Ordinal);
        var answer = await TestApp.SendAsync(browser, $"{home}/new/edit", ("Name", "Aus dem Formular"), ("m", $"{board.Amount}"), ("pk", "LastMonth"), ("p", $"{board.Day}"), ("f", $"{board.Region}"), ("fk", "In"), ("fv", "Nord"), ("Rule", "FallsBy"),
            ("Limit", "12.5"), ("c", "PreviousYear"), ("Who", $"p{board.Owner.Id}"), ("AfterData", "false"), ("Schedule", "Daily"), ("TimeOfDay", "08:30"), ("TimeZone", "Europe/London"), ("QuietFrom", "22:00"), ("QuietTo", "06:30"));
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        var id = long.Parse(answer.Headers.Location!.ToString().Split('/')[^1], null);
        var alarm = await OpenAsync(board, id);
        Assert.Equal((AlarmRule.FallsBy, 12.5m, false, new TimeOnly(22, 0), new TimeOnly(6, 30)), (alarm.Rule, alarm.Limit, alarm.AfterData, alarm.QuietFrom, alarm.QuietTo));
        Assert.Equal(new Plan(Schedule.Daily, null, new TimeOnly(8, 30), 0, null, "Europe/London"), alarm.Plan);
        Assert.Equal((Compare.PreviousYear, PeriodKind.LastMonth, "Nord"), (alarm.Query.Compare, alarm.Query.Period!.Kind, alarm.Query.Filters[0].Values[0]));
        foreach (var page in new[] { home, $"{home}/{id}", $"{home}/{id}/edit" })
        {
            Assert.Contains("Aus dem Formular", await browser.GetStringAsync(new Uri(page, UriKind.Relative)), StringComparison.Ordinal);
        }

        Assert.Contains("value=\"12.5\"", await browser.GetStringAsync(new Uri($"{home}/{id}/edit", UriKind.Relative)), StringComparison.Ordinal);
    }

    private static AlarmForm Form(SharedBoard board, string name, params Person[] to) =>
        new(name, new DataQuery { Measures = [board.Amount] }, AlarmRule.Above, 300, true, Plan.ByHand, null, null, [.. to.Select(x => "p" + x.Id)], 0);

    private async Task<Person> MemberAsync(SharedBoard board, string name, WorkspaceLevel level = WorkspaceLevel.View)
    {
        var person = await board.StrangerAsync(name);
        await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().ShareAsync(board.Owner, board.Workspace, "p" + person.Id, level));
        return person;
    }

    private Task<T> DoAsync<T>(Func<AlarmService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<AlarmService>()));

    private Task DoAsync(Func<AlarmService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<AlarmService>()));

    private Task<long> SaveAsync(SharedBoard board, AlarmForm form, Person? person = null) => DoAsync(x => x.SaveAsync(person ?? board.Owner, board.Workspace, 0, form));

    private Task<AlarmView> OpenAsync(SharedBoard board, long id, Person? person = null) => DoAsync(x => x.OpenAsync(person ?? board.Owner, board.Workspace, id));

    private async Task<AlarmState?> MineAsync(SharedBoard board, long id, Person person) => (await OpenAsync(board, id, person)).Mine;

    private Task<IReadOnlyList<AlarmEvent>> EventsAsync(SharedBoard board, long id, Person person) => DoAsync(x => x.EventsAsync(person, board.Workspace, id));

    /// <summary>What the worker does every ten seconds.</summary>
    private Task LookAsync() => app.Factory.Services.GetRequiredService<AlarmWorker>().CheckDueAsync(CancellationToken.None);
}
