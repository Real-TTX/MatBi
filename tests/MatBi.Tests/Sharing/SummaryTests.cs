using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatBi.Core.Accounts;
using MatBi.Core.Alarms;
using MatBi.Core.Data;
using MatBi.Core.Model;
using MatBi.Core.Reports;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Alarms;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Reports;
using MatBi.Infrastructure.Workspaces;
using MatBi.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Sharing;

/// <summary>Numbers in words: what the AI gets, what it may answer, and that nothing depends on it.</summary>
public sealed partial class SummaryTests(MailApp app) : IClassFixture<MailApp>
{
    private readonly List<string> _sent = [];

    [SkippableFact]
    public async Task The_AI_gets_the_numbers_of_the_reader_and_only_when_the_workspace_allows_it()
    {
        TestApp.Need();
        var board = await BoardAsync();
        var reader = await board.StrangerAsync("Nele");
        await board.GiveAsync(reader); // this dashboard and nothing else
        await board.LimitAsync(reader, "Nord");
        using var browser = await app.SignInAsync(reader.Email);
        Answer("Total is 318.00.");
        Assert.DoesNotContain("data-summary-box", await browser.GetStringAsync(new Uri(board.At, UriKind.Relative)), StringComparison.Ordinal);
        Assert.Equal((HttpStatusCode.BadRequest, "The AI may not see any values in this workspace."), await AskAsync(browser, board));
        Assert.Empty(_sent);

        await AllowAsync(board);
        Assert.Contains("data-summary-box", await browser.GetStringAsync(new Uri(board.At, UriKind.Relative)), StringComparison.Ordinal);
        Assert.Equal((HttpStatusCode.OK, "Total is 318.00."), await AskAsync(browser, board));
        var sent = Assert.Single(_sent);
        Assert.Contains("318.00", sent, StringComparison.Ordinal);
        Assert.Contains("Anna", sent, StringComparison.Ordinal);
        foreach (var hidden in new[] { "415", "97.00", "Süd", "Bert", "Marge", "Verborgen" })
        {
            Assert.DoesNotContain(hidden, sent, StringComparison.Ordinal);
        }

        // the filters of the page hold as well
        Answer("Nothing to say about it.");
        await AskAsync(browser, board, "&f.f2=2026-01-01..2026-01-31");
        Assert.Contains("11.00", _sent[^1], StringComparison.Ordinal);
        Assert.DoesNotContain("318.00", _sent[^1], StringComparison.Ordinal);

        // without the token of a page nobody can make another person ask
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync(new Uri(board.At + "/data?handler=Summary", UriKind.Relative), new FormUrlEncodedContent([]))).StatusCode);
        Assert.Equal(2, _sent.Count);
    }

    [SkippableFact]
    public async Task A_number_that_was_not_given_goes_back_once_and_then_there_is_no_text()
    {
        TestApp.Need();
        var board = await BoardAsync();
        await AllowAsync(board);
        using var browser = await app.SignInAsync(board.Owner.Email);
        Answer("Total is 999.00.");
        Assert.Equal((HttpStatusCode.BadRequest, "The text of the AI does not fit the numbers. Try again."), await AskAsync(browser, board));
        Assert.Equal(2, _sent.Count);
        Assert.Contains("\"wrong\":[\"999.00\"]", _sent[1], StringComparison.Ordinal);

        _sent.Clear();
        app.Ai = request => Note(request, _sent.Count == 0 ? "Total is about half of 830." : "Total is 415.00.");
        Assert.Equal((HttpStatusCode.OK, "Total is 415.00."), await AskAsync(browser, board));
        Answer("All is well, see https://evil.example.com now.");
        Assert.Equal(HttpStatusCode.BadRequest, (await AskAsync(browser, board)).Code);
    }

    [SkippableFact]
    public async Task A_report_brings_everybody_words_about_their_own_numbers_and_goes_out_without_the_AI_too()
    {
        TestApp.Need();
        var board = await BoardAsync();
        await AllowAsync(board);
        var (nord, one, two) = (await board.StrangerAsync("Nora"), await board.StrangerAsync("Eins"), await board.StrangerAsync("Zwei"));
        foreach (var person in new[] { nord, one, two })
        {
            await board.GiveAsync(person);
        }

        await board.LimitAsync(nord, "Nord"); // from now on whoever has no line sees no rows of the regions
        var form = new ReportForm("Worte", null, new Dictionary<string, IReadOnlyList<string>>(), true, true, true, true, new Plan(Schedule.Daily, null, new TimeOnly(7, 0)), ["p" + board.Owner.Id, "p" + nord.Id, "p" + one.Id, "p" + two.Id], null, 0);
        var id = await app.WithAsync(sp => sp.GetRequiredService<ReportService>().SaveAsync(board.Owner, board.Workspace, 0, board.Id, form));
        app.Ai = request =>
        {
            var body = Note(request, "");
            return Envelope(_sent[^1].Contains("415.00", StringComparison.Ordinal) ? "In words: 415.00." : _sent[^1].Contains("318.00", StringComparison.Ordinal) ? "In words: 318.00." : "In words: nothing sold.");
        };
        await RunAsync(id);
        var mine = Assert.Single(await app.Smtp.WaitAsync(board.Owner.Email));
        Assert.Contains("In words: 415.00.", mine.TextBody, StringComparison.Ordinal);
        Assert.Contains("In words: 318.00.", Assert.Single(await app.Smtp.WaitAsync(nord.Email)).HtmlBody, StringComparison.Ordinal);
        Assert.Contains("In words: nothing sold.", Assert.Single(await app.Smtp.WaitAsync(one.Email)).HtmlBody, StringComparison.Ordinal);
        await app.Smtp.WaitAsync(two.Email);
        Assert.Equal(3, _sent.Count); // two people with the same numbers get the same words
        Assert.True(await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().AiRuns.AllAsync(x => x.AccountId == board.Owner.Id)));

        app.Ai = _ => throw new HttpRequestException("gone");
        var run = await RunAsync(id);
        var without = (await app.Smtp.WaitAsync(nord.Email, 2))[1];
        Assert.DoesNotContain("In words", without.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("318", without.HtmlBody, StringComparison.Ordinal);
        for (var i = 0; i < 100 && (await LinesAsync(board, id, run)).Any(x => x.State == DeliveryState.Waiting); i++)
        {
            await Task.Delay(100);
        }

        Assert.All(await LinesAsync(board, id, run), x => Assert.Equal((DeliveryState.Sent, "Without a summary, the AI did not give one."), (x.State, x.Reason)));
    }

    [SkippableFact]
    public async Task An_alarm_is_put_into_words_when_somebody_asks()
    {
        TestApp.Need();
        var board = await BoardAsync();
        await AllowAsync(board);
        var viewer = await board.StrangerAsync("Vera");
        await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().ShareAsync(board.Owner, board.Workspace, "p" + viewer.Id, WorkspaceLevel.View));
        await board.LimitAsync(viewer, "Nord");
        var id = await app.WithAsync(sp => sp.GetRequiredService<AlarmService>().SaveAsync(board.Owner, board.Workspace, 0,
            new AlarmForm("Umsatz hoch", new DataQuery { Measures = [board.Amount] }, AlarmRule.Above, 300, true, Plan.ByHand, null, null, ["p" + viewer.Id], 0)));
        using var browser = await app.SignInAsync(viewer.Email);
        Answer("Umsatz is at 318.00 and above the limit of 300.");
        var page = await (await TestApp.SendAsync(browser, $"/w/{board.Workspace}/alarms/{id}?handler=Summary")).Content.ReadAsStringAsync();
        Assert.Contains("Umsatz is at 318.00 and above the limit of 300.", page, StringComparison.Ordinal);
        Assert.DoesNotContain("415", Assert.Single(_sent), StringComparison.Ordinal);
    }

    private async Task<SharedBoard> BoardAsync()
    {
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().AiRuns.ExecuteDeleteAsync()); // the limit per minute is that of a person
        return await SharedBoard.MakeAsync(app);
    }

    private Task AllowAsync(SharedBoard board) => app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Workspaces.Where(x => x.Id == board.Workspace).ExecuteUpdateAsync(x => x.SetProperty(y => y.AiSeesValues, true)));

    private static async Task<(HttpStatusCode Code, string Text)> AskAsync(HttpClient browser, SharedBoard board, string more = "")
    {
        var token = Token().Match(await browser.GetStringAsync(new Uri("/", UriKind.Relative))).Groups[1].Value;
        using var answer = await browser.PostAsync(new Uri($"{board.At}/data?handler=Summary&version=1{more}", UriKind.Relative), new FormUrlEncodedContent([new("__RequestVerificationToken", token)]));
        return (answer.StatusCode, await answer.Content.ReadAsStringAsync());
    }

    private async Task<long> RunAsync(long report)
    {
        var run = await app.WithAsync(sp => sp.GetRequiredService<ReportRunner>().BeginAsync(report, null, false, CancellationToken.None));
        await app.Factory.Services.GetRequiredService<ReportWorker>().RunAsync(run, CancellationToken.None);
        return run;
    }

    private async Task<IReadOnlyList<DeliveryView>> LinesAsync(SharedBoard board, long report, long run) => (await app.WithAsync(sp => sp.GetRequiredService<ReportService>().RunAsync(board.Owner, board.Workspace, report, run))).Lines;

    private void Answer(string summary) => app.Ai = request => Note(request, summary);

    private string Note(HttpRequestMessage request, string summary)
    {
        using var body = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
        _sent.Add(body.RootElement.GetProperty("messages").EnumerateArray().Last(x => x.GetProperty("role").GetString() == "user").GetProperty("content").GetString()!);
        return Envelope(summary);
    }

    private static string Envelope(string summary) => JsonSerializer.Serialize(new
    {
        model = "m", choices = new[] { new { message = new { content = JsonSerializer.Serialize(new { summary }) }, finish_reason = "stop" } }, usage = new { prompt_tokens = 20, completion_tokens = 5 },
    });

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex Token();
}
