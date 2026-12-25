using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Ai;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Workspaces;
using MatBi.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Ai;

/// <summary>What MatAi's chat and automations get: only released measures, only with the rights of whoever asks, and nothing for nobody.</summary>
public sealed class ToolTests(ToolApp app) : IClassFixture<ToolApp>
{
    [SkippableFact]
    public async Task A_released_measure_answers_with_the_rights_of_whoever_asks_and_says_what_was_calculated()
    {
        TestApp.Need();
        var (board, owner, nora) = await PlaceAsync();
        await board.LimitAsync(nora.Person, "Nord");

        var list = Read(await app.CallAsync("list_measures", new { workspace = board.Workspace }, nora.Subject)).GetProperty("workspaces")[0];
        var measure = Assert.Single(list.GetProperty("measures").EnumerateArray());
        Assert.Equal((board.Amount, "Umsatz"), (measure.GetProperty("id").GetInt64(), measure.GetProperty("name").GetString()));
        var columns = list.GetProperty("tables").EnumerateArray().SelectMany(x => x.GetProperty("columns").EnumerateArray()).Select(x => x.GetProperty("id").GetInt64()).ToList();
        Assert.Contains(board.Region, columns);

        var ask = new { workspace = board.Workspace, measures = new[] { board.Amount }, by = new[] { new { column = board.Region } }, period = new { kind = "between", from = "2024-01-01", to = "2026-12-31" }, filters = new[] { new { column = board.Region, kind = "in", values = new[] { "Nord", "Süd" } } } };
        var hers = Read(await app.CallAsync("query_measures", ask, nora.Subject));
        var row = Assert.Single(hers.GetProperty("rows").EnumerateArray());
        Assert.Equal(("Nord", 318m, "318.00"), (row.GetProperty("by")[0].GetString(), row.GetProperty("values")[0].GetDecimal(), row.GetProperty("shown")[0].GetString()));
        Assert.Equal(318m, hers.GetProperty("total").GetProperty("values")[0].GetDecimal());
        Assert.Equal("Umsatz by Name · From 1/1/2024 To 12/31/2026 · Name is Nord, Süd", hers.GetProperty("calculated").GetString());
        Assert.Equal(("2024-01-01", "2026-12-31"), (hers.GetProperty("period").GetProperty("from").GetString(), hers.GetProperty("period").GetProperty("to").GetString()));
        Assert.Equal("Only the rows this person may see.", hers.GetProperty("rights").GetString());
        Assert.StartsWith($"https://bi.example.com/w/{board.Workspace}/explore?m={board.Amount}", hers.GetProperty("link").GetString(), StringComparison.Ordinal);

        var all = Read(await app.CallAsync("query_measures", ask, owner.Subject));
        Assert.Equal(415m, all.GetProperty("total").GetProperty("values")[0].GetDecimal());
        Assert.False(all.TryGetProperty("rights", out _));

        // the log says who and how much, and never what
        var runs = await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().AiRuns.AsNoTracking().Include(x => x.Steps).Where(x => x.AccountId == nora.Person.Id).OrderBy(x => x.Id).ToListAsync());
        Assert.Equal([("list_measures", AiRunStatus.Done), ("query_measures", AiRunStatus.Done)], runs.Select(x => (x.Model, x.Status)));
        Assert.All(runs, x => Assert.Equal((AiAction.Tool, (long?)board.Workspace, true), (x.Action, x.WorkspaceId, x.PromptTokens > 0)));
        Assert.DoesNotContain("318", string.Concat(runs.SelectMany(x => x.Steps).Select(x => x.Text)), StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task Nobody_known_gets_nothing()
    {
        TestApp.Need();
        var (board, _, nora) = await PlaceAsync();
        var ask = new { workspace = board.Workspace, measures = new[] { board.Amount } };
        foreach (var (subject, person) in new (string?, string?)[] { (null, null), ("sub-of-nobody", null), (null, "1"), (nora.Person.Email, null), (null, nora.Person.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)) })
        {
            foreach (var (tool, arguments) in new (string, object)[] { ("list_measures", new { }), ("query_measures", ask) })
            {
                var (ok, text) = await app.CallAsync(tool, arguments, subject, person);
                Assert.False(ok);
                Assert.DoesNotContain("Umsatz", text, StringComparison.Ordinal);
                Assert.DoesNotContain("415", text, StringComparison.Ordinal);
            }
        }

        // somebody MatIdentity names here can still be in MatAi without it, and an account that is closed stays closed by every way
        Assert.True((await app.CallAsync("query_measures", ask, nora.Subject)).Ok);
        Assert.True((await app.CallAsync("connect_account", new { code = await app.WithAsync(sp => sp.GetRequiredService<ToolLinkService>().CodeAsync(nora.Person)) }, person: "77")).Ok);
        Assert.True((await app.CallAsync("query_measures", ask, person: "77")).Ok);
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Accounts.Where(x => x.Id == nora.Person.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.Disabled, true)));
        Assert.False((await app.CallAsync("query_measures", ask, nora.Subject)).Ok);
        Assert.False((await app.CallAsync("query_measures", ask, nora.Subject, "77")).Ok);
        Assert.False((await app.CallAsync("query_measures", ask, person: "77")).Ok);
        Assert.True(await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().AiRuns.AnyAsync(x => x.AccountId == null && x.Action == AiAction.Tool && x.Status == AiRunStatus.Refused)));

        using (var admin = await app.SignInAsync((await app.PersonAsync("ToolLog", AppRole.Administrator)).Email))
        {
            var log = await admin.GetStringAsync(new Uri("/admin/ai/log", UriKind.Relative));
            Assert.Contains("Unknown", log, StringComparison.Ordinal);
            Assert.DoesNotContain("Deleted account", log, StringComparison.Ordinal);
        }

        // without the key nobody even learns that there are tools, and a cookie is no key
        using var browser = await app.SignInAsync(board.Owner.Email);
        using var answer = await browser.PostAsJsonAsync("/mcp", new { jsonrpc = "2.0", id = 1, method = "tools/list" });
        Assert.Equal((HttpStatusCode.Unauthorized, ""), (answer.StatusCode, await answer.Content.ReadAsStringAsync()));
        await Assert.ThrowsAnyAsync<Exception>(() => app.CallAsync("list_measures", null, nora.Subject, key: ToolApp.Key + "x"));
    }

    [SkippableFact]
    public async Task Only_released_measures_and_open_columns_can_be_asked_for()
    {
        TestApp.Need();
        var (board, owner, nora) = await PlaceAsync();
        var (foreign, _, _) = await PlaceAsync(); // a workspace of somebody else
        var quantity = await board.Sales.ColumnAsync("Sales.Menge");
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().DataColumns.Where(x => x.Id == quantity).ExecuteUpdateAsync(x => x.SetProperty(y => y.Hidden, true)));
        foreach (var person in new[] { owner, nora })
        {
            foreach (var (why, ask) in new (string, object)[]
            {
                ($"There is no measure {board.Secret}, or it is not released", new { workspace = board.Workspace, measures = new[] { board.Secret } }),
                ("There is no measure 987654, or it is not released", new { workspace = board.Workspace, measures = new[] { 987654 } }),
                ($"There is no measure {foreign.Amount}", new { workspace = board.Workspace, measures = new[] { board.Amount, foreign.Amount } }),
                ($"There is no workspace {foreign.Workspace}", new { workspace = foreign.Workspace, measures = new[] { foreign.Amount } }),
                ($"There is no column {quantity}", new { workspace = board.Workspace, measures = new[] { board.Amount }, by = new[] { new { column = quantity } } }),
                ($"There is no column {quantity}", new { workspace = board.Workspace, measures = new[] { board.Amount }, filters = new[] { new { column = quantity, kind = "atLeast", values = new[] { "1" } } } }),
                ($"There is no column {foreign.Region}", new { workspace = board.Workspace, measures = new[] { board.Amount }, by = new[] { new { column = foreign.Region } } }),
                ("“kind” does not know “; drop table”", new { workspace = board.Workspace, measures = new[] { board.Amount }, filters = new[] { new { column = board.Region, kind = "; drop table", values = new[] { "1" } } } }),
                ("“period.kind” does not know “5”", new { workspace = board.Workspace, measures = new[] { board.Amount }, period = new { kind = "5" } }),
                ("At most two columns", new { workspace = board.Workspace, measures = new[] { board.Amount }, by = Enumerable.Repeat(new { column = board.Region }, 3) }),
                ("Name at least one measure", new { workspace = board.Workspace, measures = Array.Empty<long>() }),
            })
            {
                var (ok, text) = await app.CallAsync("query_measures", ask, person.Subject);
                Assert.False(ok);
                Assert.StartsWith(why, text, StringComparison.Ordinal);
            }
        }

        // a value cannot be more than a value, and nobody gets more rows than there may be
        var odd = Read(await app.CallAsync("query_measures", new { workspace = board.Workspace, measures = new[] { board.Amount }, by = new[] { new { column = board.Region } }, filters = new[] { new { column = board.Region, kind = "in", values = new[] { "Nord' or 1=1 --" } } }, limit = 100000 }, owner.Subject));
        Assert.Equal((0, "No data"), (odd.GetProperty("rows").GetArrayLength(), odd.GetProperty("nothing").GetString()));

        // without a calendar somebody has to say which date counts, and the answer names them
        var byDay = new { workspace = board.Workspace, measures = new[] { board.Amount }, period = new { kind = "last12Months" } };
        Assert.True((await app.CallAsync("query_measures", byDay, owner.Subject)).Ok);
        var (day, date) = (await board.Sales.ColumnAsync("Calendar.Date"), await board.Sales.ColumnAsync("Sales.Datum"));
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().DataColumns.Where(x => x.Id == day).ExecuteUpdateAsync(x => x.SetProperty(y => y.Hidden, true)));
        var which = await app.CallAsync("query_measures", byDay, owner.Subject);
        Assert.False(which.Ok);
        Assert.Contains($"{date} (Sales: Datum)", which.Text, StringComparison.Ordinal);

        // taken back
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Measures.Where(x => x.Id == board.Amount).ExecuteUpdateAsync(x => x.SetProperty(y => y.ForAi, false)));
        Assert.StartsWith($"There is no workspace {board.Workspace}", (await app.CallAsync("query_measures", new { workspace = board.Workspace, measures = new[] { board.Amount } }, owner.Subject)).Text, StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task Without_the_switch_of_the_workspace_no_number_leaves()
    {
        TestApp.Need();
        var (board, owner, _) = await PlaceAsync();
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Workspaces.Where(x => x.Id == board.Workspace).ExecuteUpdateAsync(x => x.SetProperty(y => y.AiSeesValues, false)));
        Assert.Contains("the AI may not see values", Read(await app.CallAsync("list_measures", new { workspace = board.Workspace }, owner.Subject)).GetProperty("workspaces")[0].GetProperty("note").GetString(), StringComparison.Ordinal);
        var (ok, text) = await app.CallAsync("query_measures", new { workspace = board.Workspace, measures = new[] { board.Amount } }, owner.Subject);
        Assert.False(ok);
        Assert.Contains("the AI may not see values", text, StringComparison.Ordinal);
        Assert.DoesNotContain("415", text, StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task The_limits_and_the_switch_of_the_AI_hold_here_too()
    {
        TestApp.Need();
        var (board, owner, nora) = await PlaceAsync();
        var ask = new { workspace = board.Workspace, measures = new[] { board.Amount } };
        try
        {
            await SettingsAsync(new AiSettings { PerMinute = 2 });
            Assert.True((await app.CallAsync("query_measures", ask, owner.Subject)).Ok);
            Assert.False((await app.CallAsync("query_measures", new { workspace = board.Workspace, measures = new[] { board.Secret } }, owner.Subject)).Ok); // a wrong question counts as well
            Assert.Equal("Those were many questions at once. Wait a minute.", (await app.CallAsync("query_measures", ask, owner.Subject)).Text);
            Assert.True((await app.CallAsync("query_measures", ask, nora.Subject)).Ok); // each person has their own
            await SettingsAsync(new AiSettings { Enabled = false });
            Assert.Equal("The AI is switched off.", (await app.CallAsync("query_measures", ask, nora.Subject)).Text);
        }
        finally
        {
            await SettingsAsync(new AiSettings());
        }
    }

    [SkippableFact]
    public async Task Without_MatIdentity_a_code_says_who_somebody_in_MatAi_is()
    {
        TestApp.Need();
        var (board, _, _) = await PlaceAsync();
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Accounts.Where(x => x.Id == board.Owner.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.IdentitySubject, (string?)null)));
        var ask = new { workspace = board.Workspace, measures = new[] { board.Amount } };
        var (_, stranger) = await app.CallAsync("query_measures", ask, person: "41");
        Assert.Contains("https://bi.example.com/account/matai", stranger, StringComparison.Ordinal);

        // the owner reads a code on their page; it is good once, for ten minutes, and only that account hangs on it
        using var browser = await app.SignInAsync(board.Owner.Email);
        var shown = await TestApp.SendAsync(browser, "/account/matai?handler=Code");
        var code = System.Text.RegularExpressions.Regex.Match(await shown.Content.ReadAsStringAsync(), "id=\"code\">([A-Z2-9]{4}-[A-Z2-9]{4})<").Groups[1].Value;
        Assert.Equal(9, code.Length);
        Assert.Equal(0, await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().ToolLinks.CountAsync(x => x.CodeHash == code)));
        Assert.False((await app.CallAsync("connect_account", new { code = "ABCD-2345" }, person: "41")).Ok);
        Assert.False((await app.CallAsync("connect_account", new { code })).Ok); // MatAi does not say for whom
        var (ok, text) = await app.CallAsync("connect_account", new { code = code.ToLowerInvariant() }, person: "41");
        Assert.True(ok, text);
        Assert.Equal(415m, Read(await app.CallAsync("query_measures", ask, person: "41")).GetProperty("rows")[0].GetProperty("values")[0].GetDecimal());
        Assert.False((await app.CallAsync("connect_account", new { code }, person: "42")).Ok);
        Assert.False((await app.CallAsync("query_measures", ask, person: "42")).Ok);
        Assert.Contains("Connected", await browser.GetStringAsync(new Uri("/account/matai", UriKind.Relative)), StringComparison.Ordinal);

        await LinksAsync(async links =>
        {
            // with another key it is another MatAi, whose number 41 may be somebody else
            Assert.Null(await links.FindAsync(new ToolCaller("another", "41", null)));

            // too late
            var late = await links.CodeAsync(board.Owner);
            app.Clock.Ahead += TimeSpan.FromMinutes(11);
            await Assert.ThrowsAsync<RuleException>(() => links.ConnectAsync(new ToolCaller("another", "9", null), late));
            app.Clock.Ahead = default;
        });

        // disconnected
        await TestApp.SendAsync(browser, "/account/matai?handler=Leave");
        Assert.False((await app.CallAsync("query_measures", ask, person: "41")).Ok);
    }

    [SkippableFact]
    public async Task An_editor_releases_a_measure_on_its_page_and_every_tool_says_what_it_does()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        Assert.False(await ReleasedAsync(board.Amount)); // off at first
        using var browser = await app.SignInAsync(board.Owner.Email);
        var column = await board.Sales.ColumnAsync("Sales.Betrag");
        var saved = await TestApp.SendAsync(browser, $"/w/{board.Workspace}/measures/{board.Amount}", ("Name", "Umsatz"), ("Kind", "Sum"), ("ColumnId", $"{column}"), ("Format", "Plain"), ("Decimals", "2"), ("ForAi", "true"));
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.True(await ReleasedAsync(board.Amount));

        await using var client = await app.ClientAsync(null, null, ToolApp.Key);
        var tools = await client.ListToolsAsync();
        Assert.Equal([("connect_account", false), ("list_measures", true), ("query_measures", true)], tools.OrderBy(x => x.Name, StringComparer.Ordinal).Select(x => (x.Name, x.ProtocolTool.Annotations?.ReadOnlyHint == true)));
        Assert.All(tools, x => Assert.False(x.ProtocolTool.Annotations?.DestructiveHint ?? true));
    }

    private Task<bool> ReleasedAsync(long measure) => app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Measures.Where(x => x.Id == measure).Select(x => x.ForAi).SingleAsync());

    private Task SettingsAsync(AiSettings settings) => app.WithAsync(sp => settings.SaveAsync(sp.GetRequiredService<MatBiDbContext>(), CancellationToken.None));

    private Task LinksAsync(Func<ToolLinkService, Task> work) => app.WithAsync(sp => work(sp.GetRequiredService<ToolLinkService>()));

    private static JsonElement Read((bool Ok, string Text) answer)
    {
        Assert.True(answer.Ok, answer.Text);
        return JsonSerializer.Deserialize<JsonElement>(answer.Text);
    }

    /// <summary>A workspace whose AI may see values, with one released measure; its owner and a member are linked through MatIdentity.</summary>
    private async Task<(SharedBoard Board, (Person Person, string Subject) Owner, (Person Person, string Subject) Nora)> PlaceAsync()
    {
        var board = await SharedBoard.MakeAsync(app);
        var nora = await board.StrangerAsync("Nora");
        await app.WithAsync(async sp =>
        {
            await sp.GetRequiredService<WorkspaceService>().ShareAsync(board.Owner, board.Workspace, "p" + nora.Id, WorkspaceLevel.View);
            var db = sp.GetRequiredService<MatBiDbContext>();
            await db.Workspaces.Where(x => x.Id == board.Workspace).ExecuteUpdateAsync(x => x.SetProperty(y => y.AiSeesValues, true));
            await db.Measures.Where(x => x.Id == board.Amount).ExecuteUpdateAsync(x => x.SetProperty(y => y.ForAi, true));
            await db.Accounts.Where(x => x.Id == board.Owner.Id || x.Id == nora.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.IdentitySubject, y => "sub-" + y.Id));
        });
        return (board, (board.Owner, "sub-" + board.Owner.Id), (nora, "sub-" + nora.Id));
    }
}
