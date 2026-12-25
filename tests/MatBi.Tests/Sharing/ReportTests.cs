using System.Net;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Data;
using MatBi.Core.Reports;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Instance;
using MatBi.Infrastructure.Reports;
using MatBi.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace MatBi.Tests.Sharing;

/// <summary>Reports by mail: who gets which numbers, when, and what stands in the history.</summary>
public sealed class ReportTests(MailApp app) : IClassFixture<MailApp>
{
    private static readonly Plan EveryMorning = new(Schedule.Daily, null, new TimeOnly(7, 0));

    [SkippableFact]
    public async Task Everybody_gets_the_numbers_of_their_own_rights()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var (nord, süd, gone, locked) = (await board.StrangerAsync("Nora"), await board.StrangerAsync("Sven"), await board.StrangerAsync("Gero"), await board.StrangerAsync("Lars"));
        foreach (var person in new[] { nord, süd, gone, locked })
        {
            await board.GiveAsync(person);
        }

        var rule = await board.LimitAsync(nord, "Nord");
        await app.WithAsync(sp => sp.GetRequiredService<Infrastructure.Model.RowRuleService>().SaveAsync(board.Owner, board.Workspace, 0, new Infrastructure.Model.RowRuleForm(board.Region, "p" + süd.Id, ["Süd"], 0)));
        await LinksAsync(true);
        var outside = $"extern{board.Id}@example.com";
        var id = await SaveAsync(board, Form("Wochenbericht", nord, süd, gone, locked) with { Excel = true, Csv = true, Addresses = [outside, nord.Email] });

        // between setting it up and sending it one loses the dashboard and one the account
        await app.WithAsync(async sp =>
        {
            var db = sp.GetRequiredService<MatBiDbContext>();
            await db.DashboardAccess.Where(x => x.AccountId == gone.Id).ExecuteDeleteAsync();
            await db.Accounts.Where(x => x.Id == locked.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.Disabled, true));
        });
        var run = await RunAsync(id);

        var mine = Assert.Single(await app.Smtp.WaitAsync(nord.Email));
        Assert.Contains("318", mine.TextBody, StringComparison.Ordinal);
        Assert.Contains("318", mine.HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain("415", mine.HtmlBody, StringComparison.Ordinal);
        Assert.StartsWith("Wochenbericht", mine.Subject, StringComparison.Ordinal);
        Assert.Contains($"https://bi.example.com/w/{board.Workspace}/dashboards/{board.Id}", mine.HtmlBody, StringComparison.Ordinal);
        var paper = Pdf(mine);
        Assert.Contains("Anna", paper, StringComparison.Ordinal);
        Assert.Contains("318", paper, StringComparison.Ordinal);
        Assert.DoesNotContain("Süd", paper, StringComparison.Ordinal);
        Assert.DoesNotContain("415", paper, StringComparison.Ordinal);
        Assert.DoesNotContain("97", mine.TextBody, StringComparison.Ordinal);
        var book = MailApp.Book(File(mine, ".xlsx"));
        Assert.Contains("318", book, StringComparison.Ordinal);
        Assert.True(!book.Contains("415", StringComparison.Ordinal) && !book.Contains("Süd", StringComparison.Ordinal), book);
        Assert.Contains("The dashboard is attached as PDF, Excel and CSV.", mine.TextBody, StringComparison.Ordinal);
        var tables = Csv(mine);
        Assert.True(tables.Count > 1 && tables.Keys.All(x => x.EndsWith(".csv", StringComparison.Ordinal)), string.Join(", ", tables.Keys));
        Assert.Contains(tables.Values, x => x.Contains("318", StringComparison.Ordinal));
        Assert.DoesNotContain(tables.Values, x => x.Contains("415", StringComparison.Ordinal) || x.Contains("Süd", StringComparison.Ordinal));

        var theirs = Assert.Single(await app.Smtp.WaitAsync(süd.Email));
        Assert.Contains("97", theirs.TextBody, StringComparison.Ordinal);
        Assert.DoesNotContain("318", theirs.TextBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Anna", Pdf(theirs), StringComparison.Ordinal);

        // without an account there is no right on any row of the limited tables, and nothing to click
        var foreign = Assert.Single(await app.Smtp.WaitAsync(outside));
        foreach (var number in new[] { "318", "415", "97", "Nord", "Süd", "Anna", "https://bi.example.com" })
        {
            Assert.DoesNotContain(number, foreign.HtmlBody + foreign.TextBody + Pdf(foreign) + MailApp.Book(File(foreign, ".xlsx")) + string.Concat(Csv(foreign).Values), StringComparison.Ordinal);
        }

        Assert.Empty(app.Smtp.To(gone.Email));
        Assert.Empty(app.Smtp.To(locked.Email));
        var lines = await LinesAsync(board, id, run);
        Assert.Equal(4, lines.Count); // the locked account is not even on the list any more, and the address of Nora counts as Nora
        Assert.Equal((DeliveryState.Skipped, "No access to the dashboard."), Line(lines, gone.Email));
        Assert.Equal((DeliveryState.Sent, null), Line(lines, nord.Email));
        Assert.True(rule > 0);

        // switched off for the whole installation, nobody without an account gets a mail
        await LinksAsync(false);
        lines = await LinesAsync(board, id, await RunAsync(id));
        Assert.Equal((DeliveryState.Skipped, "Links without signing in are switched off."), Line(lines, outside));
        await app.Smtp.WaitAsync(nord.Email, 2);
        Assert.Single(app.Smtp.To(outside));
    }

    [SkippableFact]
    public async Task The_filters_of_the_report_hold_and_a_filter_that_is_gone_stops_it()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var id = await SaveAsync(board, Form("Nur Nord", board.Owner) with { Fields = new Dictionary<string, IReadOnlyList<string>> { ["f.f1"] = ["Nord"] } });
        await RunAsync(id);
        var mail = Assert.Single(await app.Smtp.WaitAsync(board.Owner.Email));
        Assert.Contains("318", mail.TextBody, StringComparison.Ordinal);
        Assert.Contains("Name: Nord", mail.TextBody, StringComparison.Ordinal);
        Assert.Contains("f.f1=Nord", mail.TextBody, StringComparison.Ordinal);
        Assert.DoesNotContain("415", Pdf(mail), StringComparison.Ordinal);

        await app.WithAsync(async sp =>
        {
            var dashboards = sp.GetRequiredService<Infrastructure.Dashboards.DashboardService>();
            var draft = await dashboards.DraftAsync(board.Owner, board.Workspace, board.Id);
            var revision = await dashboards.SaveDraftAsync(board.Owner, board.Workspace, board.Id, draft.Document with { Filters = [] }, draft.Dashboard.Revision);
            await dashboards.PublishAsync(board.Owner, board.Workspace, board.Id, revision);
        });
        await RunAsync(id);
        await RunAsync(id);
        var last = (await DoAsync(x => x.RunsAsync(board.Owner, board.Workspace, id)))[0];
        Assert.Equal((RunState.Failed, 0), (last.State, last.Sent + last.Waiting));
        Assert.Contains("no longer fits", last.Error, StringComparison.Ordinal);
        var mails = await app.Smtp.WaitAsync(board.Owner.Email, 2); // the report, and one word about the failure, not two
        Assert.Contains(mails, x => x.Subject == "Report not sent" && x.TextBody!.Contains("no longer fits", StringComparison.Ordinal));
    }

    [SkippableFact]
    public async Task It_goes_out_at_its_time_once_and_not_while_it_is_paused()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var me = await board.StrangerAsync("Zeit");
        await board.GiveAsync(me);
        try
        {
            app.Clock.Set("2027-03-27T10:00:00Z");
            var id = await SaveAsync(board, Form("Zeitplan", me));
            Assert.Equal(DateTime.Parse("2027-03-28T05:00:00Z", null, System.Globalization.DateTimeStyles.AdjustToUniversal), (await OpenAsync(board, id)).NextRunAt); // that night the clock goes forward, seven o'clock stays seven o'clock
            var worker = app.Factory.Services.GetRequiredService<ReportWorker>();
            app.Clock.Set("2027-03-28T04:59:00Z");
            await worker.StartDueAsync(CancellationToken.None);
            Assert.Empty(await DoAsync(x => x.RunsAsync(board.Owner, board.Workspace, id)));
            app.Clock.Set("2027-03-31T05:00:30Z"); // MatBi was off for three days
            await worker.StartDueAsync(CancellationToken.None);
            await worker.StartDueAsync(CancellationToken.None);
            var mail = Assert.Single(await app.Smtp.WaitAsync(me.Email));
            Assert.Contains("31", mail.Subject, StringComparison.Ordinal);
            Assert.Single(await DoAsync(x => x.RunsAsync(board.Owner, board.Workspace, id)));

            await DoAsync(x => x.PauseAsync(board.Owner, board.Workspace, id, true));
            app.Clock.Set("2027-04-05T05:00:30Z");
            await worker.StartDueAsync(CancellationToken.None);
            Assert.Single(await DoAsync(x => x.RunsAsync(board.Owner, board.Workspace, id)));
            await DoAsync(x => x.PauseAsync(board.Owner, board.Workspace, id, false));
            Assert.Equal(new DateTime(2027, 4, 6, 5, 0, 0, DateTimeKind.Utc), (await OpenAsync(board, id)).NextRunAt);

            // to oneself, at any time and to nobody else
            await DoAsync(x => x.SendToMeAsync(board.Owner, board.Workspace, id));
            await app.Smtp.WaitAsync(board.Owner.Email);
            Assert.Single(app.Smtp.To(me.Email));
        }
        finally
        {
            app.Clock.Ahead = TimeSpan.Zero;
        }
    }

    [SkippableFact]
    public async Task Who_may_set_one_up_and_what_is_refused()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var (editor, viewer, stranger) = (await board.StrangerAsync("Edda"), await board.StrangerAsync("Vera"), await board.StrangerAsync("Otto"));
        foreach (var (person, level) in new[] { (editor, WorkspaceLevel.Edit), (viewer, WorkspaceLevel.View) })
        {
            await app.WithAsync(sp => sp.GetRequiredService<Infrastructure.Workspaces.WorkspaceService>().ShareAsync(board.Owner, board.Workspace, "p" + person.Id, level));
        }

        await LinksAsync(true);

        var form = Form("Bericht", editor);
        await Assert.ThrowsAsync<ForbiddenException>(() => SaveAsync(board, form, viewer));
        await Assert.ThrowsAsync<NotFoundException>(() => SaveAsync(board, form, stranger));
        await Assert.ThrowsAsync<ForbiddenException>(() => SaveAsync(board, form with { Addresses = ["a@example.com"] }, editor)); // that is up to those who manage
        Assert.Equal("Rule.Choose", (await FailsAsync(board, form with { Who = ["p" + stranger.Id] })).Key); // somebody who sees nothing here cannot be put on the list
        Assert.Equal("Report.Nobody", (await FailsAsync(board, form with { Who = [] })).Key);
        Assert.Equal("Report.Nothing", (await FailsAsync(board, form with { Pdf = false, Figures = false })).Key);
        Assert.Equal("Rule.Email", (await FailsAsync(board, form with { Addresses = ["nobody"] })).Key);
        Assert.Equal("Rule.TimeOfDay", (await FailsAsync(board, form with { Plan = new Plan(Schedule.Daily) })).Key);
        Assert.Equal("Rule.Choose", (await FailsAsync(board, form with { Plan = new Plan(Schedule.Minutes, 5) })).Key);
        Assert.Equal("Dashboard.Filter", (await FailsAsync(board, form with { Fields = new Dictionary<string, IReadOnlyList<string>> { ["f.f9"] = ["x"] } })).Key);
        await LinksAsync(false);
        Assert.Equal("Link.Off", (await FailsAsync(board, form with { Addresses = ["a@example.com"] })).Key);

        var id = await SaveAsync(board, form, editor);
        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => x.OpenAsync(viewer, board.Workspace, id)));
        var other = await SharedBoard.MakeAsync(app);
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => x.OpenAsync(other.Owner, other.Workspace, id)));
        await Assert.ThrowsAsync<ConflictException>(() => app.WithAsync(sp => sp.GetRequiredService<ReportService>().SaveAsync(editor, board.Workspace, id, 0, form with { Version = 7 })));

        // a server that refuses somebody is a failure in the history
        app.Smtp.Refused.Add(editor.Email);
        var run = await RunAsync(id);
        for (var i = 0; i < 100 && (await LinesAsync(board, id, run))[0].State == DeliveryState.Waiting; i++)
        {
            await Task.Delay(100);
        }

        Assert.Equal((DeliveryState.Failed, "The mail server did not take the mail."), Line(await LinesAsync(board, id, run), editor.Email));
    }

    [SkippableFact]
    public async Task The_form_keeps_what_is_chosen()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var browser = await app.SignInAsync(board.Owner.Email);
        var home = $"/w/{board.Workspace}/reports";
        var fresh = await browser.GetStringAsync(new Uri($"{home}/new/edit?dashboard={board.Id}&f.f1=Nord&f.f2=LastMonth", UriKind.Relative));
        Assert.Contains("value=\"Nord\"", fresh, StringComparison.Ordinal);
        Assert.Contains("value=\"LastMonth\"", fresh, StringComparison.Ordinal);
        var answer = await TestApp.SendAsync(browser, $"{home}/new/edit?dashboard={board.Id}", ("Dashboard", $"{board.Id}"), ("Name", "Aus dem Formular"), ("Pdf", "true"), ("Figures", "false"), ("f.f1", "Nord"), ("f.f2", "2026-01-01..2026-03-31"),
            ("Who", $"p{board.Owner.Id}"), ("Schedule", "Monthly"), ("MonthDay", "31"), ("TimeOfDay", "18:15"), ("TimeZone", "Europe/London"));
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        var id = long.Parse(answer.Headers.Location!.ToString().Split('/')[^1], null);
        var report = await OpenAsync(board, id);
        Assert.Equal(new Plan(Schedule.Monthly, null, new TimeOnly(18, 15), 0, 31, "Europe/London"), report.Plan);
        Assert.Equal((true, false), (report.Pdf, report.Figures));
        Assert.Equal(["Nord"], report.Fields["f.f1"]);
        Assert.Equal(["2026-01-01..2026-03-31"], report.Fields["f.f2"]);
        foreach (var page in new[] { home, $"{home}/{id}", $"{home}/{id}/edit" })
        {
            Assert.Contains("Aus dem Formular", await browser.GetStringAsync(new Uri(page, UriKind.Relative)), StringComparison.Ordinal);
        }
    }

    [SkippableFact]
    public async Task An_administrator_sees_at_once_whether_mail_works()
    {
        TestApp.Need();
        var admin = await app.PersonAsync("Tessa" + Guid.NewGuid().ToString("N")[..6], AppRole.Administrator);
        using var browser = await app.SignInAsync(admin.Email);
        Assert.Contains($"Test mail sent to {admin.Email}.", await PostAsync(), StringComparison.Ordinal);
        Assert.Equal("Test mail from MatBi", Assert.Single(await app.Smtp.WaitAsync(admin.Email)).Subject);
        app.Smtp.Refused.Add(admin.Email);
        Assert.Contains("The mail did not go out: ", await PostAsync(), StringComparison.Ordinal);

        async Task<string> PostAsync()
        {
            using var answer = await TestApp.SendAsync(browser, "/admin/system?handler=Mail");
            return answer.StatusCode == HttpStatusCode.Redirect ? await browser.GetStringAsync(new Uri("/admin/system", UriKind.Relative)) : await answer.Content.ReadAsStringAsync();
        }
    }

    private static ReportForm Form(string name, params Person[] to) =>
        new(name, null, new Dictionary<string, IReadOnlyList<string>>(), true, false, true, false, EveryMorning, [.. to.Select(x => "p" + x.Id)], null, 0);

    private static string Pdf(MimeMessage mail) => ExportTests.Words(File(mail, ".pdf")).Words;

    /// <summary>One file for each tile, by its name.</summary>
    private static Dictionary<string, string> Csv(MimeMessage mail)
    {
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(File(mail, ".zip")));
        return zip.Entries.ToDictionary(x => x.FullName, x =>
        {
            using var text = new StreamReader(x.Open());
            return text.ReadToEnd();
        });
    }

    private static byte[] File(MimeMessage mail, string ending)
    {
        var part = mail.Attachments.OfType<MimePart>().Single(x => x.FileName!.EndsWith(ending, StringComparison.Ordinal));
        using var file = new MemoryStream();
        part.Content!.DecodeTo(file);
        return file.ToArray();
    }

    private static (DeliveryState, string?) Line(IReadOnlyList<DeliveryView> lines, string email) => lines.Single(x => x.Email == email) is var line ? (line.State, line.Reason) : default;

    private Task<T> DoAsync<T>(Func<ReportService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<ReportService>()));

    private Task DoAsync(Func<ReportService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<ReportService>()));

    private Task<long> SaveAsync(SharedBoard board, ReportForm form, Person? person = null) => DoAsync(x => x.SaveAsync(person ?? board.Owner, board.Workspace, 0, board.Id, form));

    private Task<RuleException> FailsAsync(SharedBoard board, ReportForm form) => Assert.ThrowsAsync<RuleException>(() => SaveAsync(board, form));

    private Task<ReportView> OpenAsync(SharedBoard board, long id) => DoAsync(x => x.OpenAsync(board.Owner, board.Workspace, id));

    /// <summary>One run to everybody, from its beginning to its end.</summary>
    private async Task<long> RunAsync(long report)
    {
        var run = await app.WithAsync(sp => sp.GetRequiredService<ReportRunner>().BeginAsync(report, null, false, CancellationToken.None));
        await app.Factory.Services.GetRequiredService<ReportWorker>().RunAsync(run, CancellationToken.None);
        return run;
    }

    private async Task<IReadOnlyList<DeliveryView>> LinesAsync(SharedBoard board, long report, long run) => (await DoAsync(x => x.RunAsync(board.Owner, board.Workspace, report, run))).Lines;

    private Task LinksAsync(bool on) => app.WithAsync(sp => sp.GetRequiredService<InstanceService>().SaveLinksAsync(new Person(1, "Admin", "admin@example.com", "en", AppRole.Administrator), on));
}
