using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Imports;
using MatBi.Infrastructure.Instance;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Sources;
using MatBi.Infrastructure.Workspaces;
using MatBi.Infrastructure.Tables;
using MatBi.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Loading;

/// <summary>Data from another Mat app: approval, loading, what has changed, what is gone, and what the app proposes.</summary>
public sealed partial class AppSourceTests(TestApp app) : IClassFixture<TestApp>
{
    private static readonly Plan ByHand = new(Schedule.ByHand, null, null, 0, null, "Europe/Berlin");

    [SkippableFact]
    public async Task An_app_is_connected_with_an_approval_and_without_a_password()
    {
        TestApp.Need();
        var (person, workspace, bills) = await PlaceAsync();
        var asked = await AppsAsync(x => x.AskAsync(person, workspace, 0, "bills.example/", "bi.example"));
        Assert.Equal(("Bills", "ABCD-EFGH", "https://bills.example/link?code=ABCD-EFGH"), (asked.AppName, asked.Code, asked.Url));
        Assert.DoesNotContain("secret-device-code", asked.Ticket, StringComparison.Ordinal);
        Assert.Equal(AppApproval.Waiting, (await AppsAsync(x => x.ConnectAsync(person, workspace, asked.Ticket))).State);

        // the ticket is only good for the one who asked, in the workspace it was asked for
        var (other, elsewhere, _) = await PlaceAsync(bills);
        bills.Approval = "ok";
        Assert.Equal(AppApproval.Gone, (await AppsAsync(x => x.ConnectAsync(other, elsewhere, asked.Ticket))).State);
        Assert.Equal(AppApproval.Gone, (await AppsAsync(x => x.ConnectAsync(person, workspace, asked.Ticket + "x"))).State);

        var (state, source) = await AppsAsync(x => x.ConnectAsync(person, workspace, asked.Ticket));
        Assert.Equal(AppApproval.Connected, state);
        var stored = await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().DataSources.AsNoTracking().SingleAsync(x => x.Id == source));
        Assert.Equal((SourceKind.App, "Bills", "https://bills.example", "bills", "Ada"), (stored.Kind, stored.Name, stored.Settings.Url, stored.Settings.App, stored.Settings.Account));
        Assert.DoesNotContain(bills.Token!, stored.ProtectedSecret, StringComparison.Ordinal);

        // connecting the same app again renews the source instead of making another
        var before = bills.Token;
        Assert.Equal(source, await ConnectAsync(person, workspace, bills));
        Assert.NotEqual(before, bills.Token);
        Assert.Equal([before], bills.Left); // the approval it had goes back
        Assert.Single(await app.WithAsync(sp => sp.GetRequiredService<DataSourceService>().ListAsync(person, workspace)));

        // only the name can be changed, and deleting gives the approval back
        await app.WithAsync(async sp =>
        {
            var sources = sp.GetRequiredService<DataSourceService>();
            var view = await sources.OpenAsync(person, workspace, source);
            await sources.SaveAsync(person, workspace, source, new SourceForm("Our bills", SourceKind.App, new SourceSettings { Url = "http://evil.example" }, "x", view.Version));
            Assert.Equal(("Our bills", "https://bills.example"), ((await sources.OpenAsync(person, workspace, source)).Name, (await sources.OpenAsync(person, workspace, source)).Settings.Url));
            Assert.Equal("Rule.Choose", (await Assert.ThrowsAsync<RuleException>(() => sources.SaveAsync(person, workspace, 0, new SourceForm("Trick", SourceKind.App, new SourceSettings { Url = "http://evil.example" }, "x", 0)))).Key);
            await sources.DeleteAsync(person, workspace, source);
        });
        Assert.Null(bills.Token);
    }

    [SkippableFact]
    public async Task A_refusal_and_an_end_are_said()
    {
        TestApp.Need();
        var (person, workspace, bills) = await PlaceAsync();
        foreach (var (answer, state) in new[] { ("access_denied", AppApproval.Denied), ("expired_token", AppApproval.Gone) })
        {
            bills.Approval = answer;
            var asked = await AppsAsync(x => x.AskAsync(person, workspace, 0, FakeMatApp.Address, "bi.example"));
            Assert.Equal(state, (await AppsAsync(x => x.ConnectAsync(person, workspace, asked.Ticket))).State);
        }

        bills.Versions = [2, 3];
        var error = await Assert.ThrowsAsync<RuleException>(() => AppsAsync(x => x.AskAsync(person, workspace, 0, FakeMatApp.Address, "bi.example")));
        Assert.Equal(("Load.App.Version", "Bills", "2, 3", 1), (error.Key, error.Values[0], error.Values[1], error.Values[2]));
        app.Web = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>") };
        Assert.Equal("Load.App.None", (await Assert.ThrowsAsync<RuleException>(() => AppsAsync(x => x.AskAsync(person, workspace, 0, "http://page.example", "bi.example")))).Key);
        Assert.Equal("Rule.Url", (await Assert.ThrowsAsync<RuleException>(() => AppsAsync(x => x.AskAsync(person, workspace, 0, "ftp://page.example", "bi.example")))).Key);
    }

    [SkippableFact]
    public async Task Addresses_on_this_machine_need_an_administrator()
    {
        TestApp.Need();
        var (person, workspace, _) = await PlaceAsync();
        app.Web = null;
        async Task<string> AskAsync(string address) => (await Assert.ThrowsAsync<RuleException>(() => AppsAsync(x => x.AskAsync(person, workspace, 0, address, "bi.example")))).Key;
        Assert.Equal("Load.Address", await AskAsync("http://127.0.0.1:9"));
        Assert.Equal("Load.Address", await AskAsync("http://localhost:9"));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<InstanceService>().SaveLocalAsync(person, true)));
        var admin = await app.PersonAsync("Admin" + Guid.NewGuid().ToString("N")[..6], AppRole.Administrator);
        await app.WithAsync(sp => sp.GetRequiredService<InstanceService>().SaveLocalAsync(admin, true));
        Assert.Equal("Load.NoAnswer", await AskAsync("http://127.0.0.1:9")); // allowed, but nobody listens there
        Assert.Equal("Load.Address", await AskAsync("http://169.254.169.254")); // never
        Assert.Equal("Load.Address", await AskAsync("http://0.0.0.0:9"));
        await app.WithAsync(sp => sp.GetRequiredService<InstanceService>().SaveLocalAsync(admin, false));
        Assert.Equal("Load.Address", await AskAsync("http://127.0.0.1:9"));
    }

    [SkippableFact]
    public async Task Rows_come_in_pages_and_later_only_what_has_changed()
    {
        TestApp.Need();
        var (person, workspace, bills) = await PlaceAsync();
        for (var i = 1; i <= 10; i++)
        {
            bills.Set("invoices", i, i % 2 + 1, $"2026-0{i % 9 + 1}-01", $"{i}.10", i != 10);
        }

        var source = await ConnectAsync(person, workspace, bills);
        bills.Asked.Clear();
        Assert.Equal(2, await AppsAsync(x => x.LoadAsync(person, workspace, source, ["customers", "invoices"], ByHand)));
        await IdleAsync(person, workspace);
        Assert.Equal(4, bills.Asked.Count(x => x.Contains("/invoices/", StringComparison.Ordinal))); // three in a page
        Assert.All(bills.Tokens.TakeLast(3), x => Assert.Equal(bills.Token, x));
        Assert.Equal((10L, 55m + 1.0m), await SumAsync(person, workspace));

        // the names people read come from the app, the numbers that only tie things together are hidden
        var columns = await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().DataColumns.AsNoTracking().Where(x => x.DataTable!.WorkspaceId == workspace && x.DataTable.Name == "Invoices").OrderBy(x => x.Position).ToListAsync());
        Assert.Equal([("Id", true, ColumnType.Whole), ("Customer id", true, ColumnType.Whole), ("Date", false, ColumnType.Date), ("Net", false, ColumnType.Decimal), ("Issued", false, ColumnType.YesNo)], columns.Select(x => (x.Name, x.Hidden, x.Type)));

        // nothing new: one question, no row
        Assert.Equal(0, await AgainAsync(person, workspace, "Invoices"));
        Assert.Contains("since=", bills.Asked[^1], StringComparison.Ordinal);
        Assert.Equal((10L, 56m), await SumAsync(person, workspace));

        // one new, one changed, one gone, one that came and went
        bills.Set("invoices", 11, 1, "2026-05-01", "1000.01", true);
        bills.Set("invoices", 3, 1, "2026-05-01", "0.03", true);
        bills.Drop("invoices", 10);
        bills.Set("invoices", 12, 1, "2026-05-01", "5", true);
        bills.Drop("invoices", 12);
        Assert.Equal(2, await AgainAsync(person, workspace, "Invoices"));
        Assert.Equal((10L, 56m + 1000.01m - 3.10m + 0.03m - 10.10m), await SumAsync(person, workspace));
        Assert.Equal(0, await AgainAsync(person, workspace, "Invoices"));

        // a row that changes while the pages are read is there once, whichever page it stood on
        bills.Set("invoices", 20, 1, "2026-05-01", "1", true);
        for (var i = 21; i <= 30; i++)
        {
            bills.Set("invoices", i, 1, "2026-05-01", "1", true);
        }

        var pages = 0;
        bills.Between = () =>
        {
            if (++pages == 1)
            {
                bills.Set("invoices", 20, 1, "2026-05-01", "2", true);
                bills.Set("invoices", 30, 1, "2026-05-01", "2", true);
                bills.Drop("invoices", 25);
            }
        };
        await AgainAsync(person, workspace, "Invoices");
        bills.Between = null;
        await AgainAsync(person, workspace, "Invoices");
        Assert.Equal((20L, 1042.84m + 12m), await SumAsync(person, workspace));
    }

    [SkippableFact]
    public async Task A_deletion_nobody_told_is_noticed_and_everything_is_loaded_again()
    {
        TestApp.Need();
        var (person, workspace, bills) = await PlaceAsync();
        await ReadyAsync(person, workspace, bills);
        bills.Tables["invoices"].Remove(2);
        bills.Asked.Clear();
        Assert.Equal(2, await AgainAsync(person, workspace, "Invoices")); // all of them again
        Assert.Equal([true, false], bills.Asked.Where(x => x.Contains("/invoices/", StringComparison.Ordinal)).Select(x => x.Contains("since=", StringComparison.Ordinal)));
        Assert.Equal((2L, 400m), await SumAsync(person, workspace));

        // the app may also say itself that it sends everything
        bills.Bend = (path, answer) =>
        {
            if (path.EndsWith("/rows", StringComparison.Ordinal))
            {
                answer["full"] = true;
                answer["rows"] = new JsonArray(new JsonArray(7, 1, "2026-01-01", "7.70", true));
                answer["total"] = 1;
            }
        };
        Assert.Equal(1, await AgainAsync(person, workspace, "Invoices"));
        Assert.Equal((1L, 7.70m), await SumAsync(person, workspace));

        // another amount without a word among the changes, as after a restored backup: once a week everything comes again
        bills.Bend = null;
        async Task<long> LaterAsync()
        {
            await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Imports.Where(x => x.WorkspaceId == workspace).ExecuteUpdateAsync(x => x.SetProperty(y => y.FullAt, DateTime.UtcNow.AddDays(-8))));
            return await AgainAsync(person, workspace, "Invoices");
        }

        Assert.Equal(2, await LaterAsync());
        Assert.Equal((2L, 400m), await SumAsync(person, workspace));
        bills.Tables["invoices"][3].Row[3] = "9";
        Assert.Equal(0, await AgainAsync(person, workspace, "Invoices"));
        Assert.Equal(2, await LaterAsync());
        Assert.Equal((2L, 109m), await SumAsync(person, workspace));
        Assert.Equal(0, await AgainAsync(person, workspace, "Invoices"));
    }

    [SkippableFact]
    public async Task A_run_that_fails_says_why_and_keeps_the_rows()
    {
        TestApp.Need();
        var (person, workspace, bills) = await PlaceAsync();
        var source = await ReadyAsync(person, workspace, bills);
        bills.Set("invoices", 4, 1, "2026-05-01", "1", true);

        async Task FailsAsync(string key, Action<string, JsonObject> bend)
        {
            bills.Bend = bend;
            var run = await RunAsync(person, workspace, "Invoices");
            Assert.Equal((RunState.Failed, key), (run.State, await KeyAsync(run.Id)));
            Assert.Equal((3L, 600m), await SumAsync(person, workspace));
        }

        await FailsAsync("Load.App.Broken", (_, answer) => answer["version"] = 2);
        await FailsAsync("Load.App.NoTable", (path, answer) =>
        {
            if (path == "/v1/schema")
            {
                answer["tables"]!.AsArray().RemoveAt(1);
                answer["relationships"] = answer["measures"] = answer["dashboards"] = null;
                (answer["relationships"], answer["measures"], answer["dashboards"]) = (new JsonArray(), new JsonArray(), new JsonArray());
            }
        });
        await FailsAsync("Load.App.Twice", (path, answer) => Rows(path, answer, x => x.Add(x[0]!.DeepClone())));
        await FailsAsync("Load.DoesNotFit", (path, answer) => Rows(path, answer, x => x[0]![3] = 1.5)); // a floating point number is no amount
        await FailsAsync("Load.DoesNotFit", (path, answer) => Rows(path, answer, x => x[0]![2] = "31.12.2026"));
        await FailsAsync("Load.App.NoAnswer", (path, answer) => { if (path.EndsWith("/rows", StringComparison.Ordinal)) { answer["next"] = "0,99,0,0"; } }); // the same page for ever
        await FailsAsync("Load.App.Broken", (path, answer) => { if (path.EndsWith("/rows", StringComparison.Ordinal)) { answer["columns"]!.AsArray().RemoveAt(3); } });

        // withdrawn over there: every run says so, and so does the page
        bills.Bend = null;
        bills.Token = null;
        var run = await RunAsync(person, workspace, "Invoices");
        Assert.Equal((RunState.Failed, "Load.App.Withdrawn"), (run.State, await KeyAsync(run.Id)));
        Assert.Contains("Bills", run.Error, StringComparison.Ordinal);
        Assert.Equal("Load.App.Withdrawn", (await Assert.ThrowsAsync<RuleException>(() => AppsAsync(x => x.OfferAsync(person, workspace, source)))).Key);
        Assert.Equal((3L, 600m), await SumAsync(person, workspace));

        // connected again it goes on where it stopped
        Assert.Equal(source, await ConnectAsync(person, workspace, bills));
        Assert.Equal(1, await AgainAsync(person, workspace, "Invoices"));
        Assert.Equal((4L, 601m), await SumAsync(person, workspace));

        static void Rows(string path, JsonObject answer, Action<JsonArray> change)
        {
            if (path.EndsWith("/rows", StringComparison.Ordinal))
            {
                change(answer["rows"]!.AsArray());
            }
        }
    }

    [SkippableFact]
    public async Task Another_shape_of_the_table_loads_everything()
    {
        TestApp.Need();
        var (person, workspace, bills) = await PlaceAsync();
        await ReadyAsync(person, workspace, bills);
        bills.Bend = (path, answer) =>
        {
            if (path == "/v1/schema")
            {
                answer["tables"]![1]!["columns"]!.AsArray().Add(new JsonObject { ["name"] = "tax", ["label"] = "Tax", ["type"] = "decimal" });
            }
            else
            {
                answer["columns"]!.AsArray().Insert(0, "tax");
                answer["rows"]!.AsArray().ToList().ForEach(x => x!.AsArray().Insert(0, "0.19"));
            }
        };
        Assert.Equal(3, await AgainAsync(person, workspace, "Invoices"));
        Assert.Equal((3L, 600m), await SumAsync(person, workspace));
        Assert.Equal(0, await AgainAsync(person, workspace, "Invoices"));
    }

    [SkippableFact]
    public async Task What_the_app_proposes_comes_in_only_when_it_is_ticked()
    {
        TestApp.Need();
        var (person, workspace, bills) = await PlaceAsync();
        var source = await ConnectAsync(person, workspace, bills);
        Fill(bills);
        var offer = await AppsAsync(x => x.OfferAsync(person, workspace, source));
        Assert.Equal(["Customers", "Invoices"], offer.Tables.Select(x => x.Label));
        Assert.Empty(offer.Ready); // the tables come first
        Assert.Empty(await app.WithAsync(sp => sp.GetRequiredService<TableService>().ListAsync(person, workspace)));

        await AppsAsync(x => x.LoadAsync(person, workspace, source, ["invoices"], ByHand));
        await IdleAsync(person, workspace);
        offer = await AppsAsync(x => x.OfferAsync(person, workspace, source));
        Assert.Equal(["revenue", "issued", "each", "revenue"], offer.Measures.Concat(offer.Dashboards).Where(x => x.Possible).Select(x => x.Id));
        Assert.DoesNotContain(offer.Relationships, x => x.Possible);
        await AppsAsync(x => x.LoadAsync(person, workspace, source, ["customers"], ByHand));
        await IdleAsync(person, workspace);
        Assert.Equal("App.NoTable", (await Assert.ThrowsAsync<RuleException>(() => AppsAsync(x => x.LoadAsync(person, workspace, source, ["customers"], ByHand)))).Key);

        Assert.Equal(0, (await AppsAsync(x => x.AdoptAsync(person, workspace, source, ["measure:nonsense", "else"]))).Made);
        var done = await AppsAsync(x => x.AdoptAsync(person, workspace, source, ["join:invoices.customerId-customers.id", "dashboard:revenue"]));
        Assert.Empty(done.Problems);
        Assert.Equal(5, done.Made); // the relationship, the three measures the dashboard needs, and the dashboard
        Assert.Empty((await AppsAsync(x => x.OfferAsync(person, workspace, source))).Ready);

        var measure = (await app.WithAsync(sp => sp.GetRequiredService<ModelService>().MeasuresAsync(person, workspace))).Single(x => x.Name == "Revenue");
        Assert.Equal((MeasureKind.Formula, NumberFormat.Currency, "€", "sum(if([Issued], [Net], 0))"), (measure.Kind, measure.Format, measure.Currency, measure.Formula));
        var content = await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().ContentAsync(person, workspace, done.Dashboard!.Value));
        Assert.Equal(1, content.Number); // published
        Assert.Equal([TileKind.Number, TileKind.Bar, TileKind.Bar, TileKind.Table], content.Document.Tiles.Select(x => x.Kind));
        Assert.Equal(2, content.Document.Filters.Count);
        foreach (var tile in content.Document.Tiles)
        {
            var answer = await app.WithAsync(sp => sp.GetRequiredService<TileService>().TileAsync(person, workspace, done.Dashboard!.Value, null, new TileRequest(tile.Id, [])));
            Assert.NotNull(answer.Result);
        }

        // a renamed measure is still known, so nothing comes twice
        await app.WithAsync(sp => sp.GetRequiredService<ModelService>().SaveMeasureAsync(person, workspace, measure.Id, new MeasureForm("Umsatz", null, measure.Kind, measure.TableId, null, null, null, measure.Formula, measure.Format, 2, "€", measure.Version)));
        Assert.Empty((await AppsAsync(x => x.OfferAsync(person, workspace, source))).Ready);
    }

    [SkippableFact]
    public async Task Only_who_may_change_the_workspace_connects_and_loads()
    {
        TestApp.Need();
        var (person, workspace, bills) = await PlaceAsync();
        var source = await ConnectAsync(person, workspace, bills);
        var viewer = await app.PersonAsync("V" + Guid.NewGuid().ToString("N")[..8]);
        await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().ShareAsync(person, workspace, "p" + viewer.Id, WorkspaceLevel.View));
        await Assert.ThrowsAsync<ForbiddenException>(() => AppsAsync(x => x.AskAsync(viewer, workspace, 0, FakeMatApp.Address, "x")));
        await Assert.ThrowsAsync<ForbiddenException>(() => AppsAsync(x => x.OfferAsync(viewer, workspace, source)));
        await Assert.ThrowsAsync<ForbiddenException>(() => AppsAsync(x => x.LoadAsync(viewer, workspace, source, ["customers"], ByHand)));
        await Assert.ThrowsAsync<ForbiddenException>(() => AppsAsync(x => x.AdoptAsync(viewer, workspace, source, ["measure:revenue"])));
        var (other, elsewhere, _) = await PlaceAsync(bills);
        await Assert.ThrowsAsync<NotFoundException>(() => AppsAsync(x => x.OfferAsync(other, elsewhere, source)));
        await Assert.ThrowsAsync<NotFoundException>(() => AppsAsync(x => x.AskAsync(other, elsewhere, source, null, "x")));
    }

    [SkippableFact]
    public async Task The_pages_go_from_the_address_to_the_dashboard()
    {
        TestApp.Need();
        var (person, workspace, bills) = await PlaceAsync();
        Fill(bills);
        var browser = await app.SignInAsync(person.Email);
        var page = $"/w/{workspace}/sources/app";
        var answer = await (await TestApp.SendAsync(browser, page, ("Url", FakeMatApp.Address))).Content.ReadAsStringAsync();
        Assert.Contains("ABCD-EFGH", answer, StringComparison.Ordinal);
        Assert.Contains("href=\"https://bills.example/link?code=ABCD-EFGH\"", answer, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-device-code", answer, StringComparison.Ordinal);
        var ticket = Ticket().Match(answer).Groups[1].Value;

        Assert.Equal("{}", await (await TestApp.SendAsync(browser, page + "?handler=Look&quiet=true", ("Ticket", ticket), ("AppName", "Bills"))).Content.ReadAsStringAsync());
        bills.Approval = "ok";
        var done = await TestApp.SendAsync(browser, page + "?handler=Look", ("Ticket", ticket), ("AppName", "Bills"));
        var offer = done.Headers.Location!.OriginalString;
        Assert.Matches($"^/w/{workspace}/sources/\\d+/app$", offer);

        await TestApp.SendAsync(browser, offer + "?handler=Tables", ("Pick", "customers"), ("Pick", "invoices"), ("Schedule", "ByHand"), ("TimeZone", "Europe/Berlin"));
        await IdleAsync(person, workspace);
        var made = await TestApp.SendAsync(browser, offer + "?handler=Adopt", ("Pick", "dashboard:revenue"), ("Pick", "join:invoices.customerId-customers.id"));
        Assert.Matches($"^/w/{workspace}/dashboards/\\d+$", made.Headers.Location!.OriginalString);

        bills.Token = null;
        var gone = await (await browser.GetAsync(new Uri(offer, UriKind.Relative))).Content.ReadAsStringAsync();
        Assert.Contains("Bills has ended the access.", gone, StringComparison.Ordinal);
        Assert.Contains("/sources/app?renew=", gone, StringComparison.Ordinal);
    }

    private static void Fill(FakeMatApp bills)
    {
        bills.Set("customers", 1, "Anna", true);
        bills.Set("customers", 2, "Bert", false);
        bills.Set("invoices", 1, 1, "2026-01-01", "100", true);
        bills.Set("invoices", 2, 2, "2026-02-01", "200.00", true);
        bills.Set("invoices", 3, 1, "2026-03-01", "300", true);
    }

    private async Task<long> ReadyAsync(Person person, long workspace, FakeMatApp bills)
    {
        Fill(bills);
        var source = await ConnectAsync(person, workspace, bills);
        await AppsAsync(x => x.LoadAsync(person, workspace, source, ["customers", "invoices"], ByHand));
        await IdleAsync(person, workspace);
        Assert.Equal((3L, 600m), await SumAsync(person, workspace));
        return source;
    }

    private async Task<(Person Person, long Workspace, FakeMatApp Bills)> PlaceAsync(FakeMatApp? bills = null)
    {
        bills ??= new FakeMatApp();
        app.Web = bills.Answer;
        var person = await app.PersonAsync("B" + Guid.NewGuid().ToString("N")[..8], AppRole.Creator);
        return (person, await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().CreateAsync(person, new WorkspaceForm("Bills", null, "#6d5df6", false, 0))), bills);
    }

    private Task<T> AppsAsync<T>(Func<AppSourceService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<AppSourceService>()));

    private async Task<long> ConnectAsync(Person person, long workspace, FakeMatApp bills)
    {
        bills.Approval = "ok";
        var asked = await AppsAsync(x => x.AskAsync(person, workspace, 0, "bills.example", "bi.example"));
        var (state, source) = await AppsAsync(x => x.ConnectAsync(person, workspace, asked.Ticket));
        Assert.Equal(AppApproval.Connected, state);
        return source;
    }

    private async Task<long> AgainAsync(Person person, long workspace, string table)
    {
        var run = await RunAsync(person, workspace, table);
        Assert.Equal((RunState.Done, null), (run.State, run.Error));
        return run.Rows;
    }

    private async Task<RunView> RunAsync(Person person, long workspace, string table)
    {
        var import = (await app.WithAsync(sp => sp.GetRequiredService<ImportService>().ListAsync(person, workspace))).Single(x => x.TableName == table).Id;
        await app.WithAsync(sp => sp.GetRequiredService<ImportService>().StartAsync(person, workspace, import));
        await IdleAsync(person, workspace);
        return (await app.WithAsync(sp => sp.GetRequiredService<ImportService>().OpenAsync(person, workspace, import))).Last!;
    }

    private async Task IdleAsync(Person person, long workspace)
    {
        for (var i = 0; i < 200; i++)
        {
            if ((await app.WithAsync(sp => sp.GetRequiredService<ImportService>().ListAsync(person, workspace))).All(x => x.Last is { State: not RunState.Running }))
            {
                return;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException();
    }

    private Task<string?> KeyAsync(long run) => app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().ImportRuns.Where(x => x.Id == run).Select(x => x.Error).SingleAsync());

    /// <summary>How many invoices there are and what they come to, as every tile would say it.</summary>
    private async Task<(long Count, decimal Net)> SumAsync(Person person, long workspace)
    {
        var tables = await app.WithAsync(sp => sp.GetRequiredService<TableService>().ListAsync(person, workspace));
        var table = tables.Single(x => x.Name == "Invoices");
        var net = (await app.WithAsync(sp => sp.GetRequiredService<TableService>().ColumnsAsync(person, workspace, table.Id))).Single(x => x.Name == "Net").Id;
        var known = await app.WithAsync(sp => sp.GetRequiredService<ModelService>().MeasuresAsync(person, workspace));
        async Task<long> MeasureAsync(string name, MeasureKind kind, long? column) => known.FirstOrDefault(x => x.Name == name)?.Id
            ?? await app.WithAsync(sp => sp.GetRequiredService<ModelService>().SaveMeasureAsync(person, workspace, 0, new MeasureForm(name, null, kind, table.Id, column, null, null, null, NumberFormat.Plain, 2, null, 0)));
        var query = new DataQuery { Measures = [await MeasureAsync("Test count", MeasureKind.Count, null), await MeasureAsync("Test net", MeasureKind.Sum, net)] };
        var row = (await app.WithAsync(sp => sp.GetRequiredService<QueryService>().RunAsync(person, workspace, query))).Rows.Single();
        return (Convert.ToInt64(row.Values[0], System.Globalization.CultureInfo.InvariantCulture), Convert.ToDecimal(row.Values[1], System.Globalization.CultureInfo.InvariantCulture));
    }

    [GeneratedRegex("name=\"Ticket\" value=\"([^\"]+)\"")]
    private static partial Regex Ticket();
}
