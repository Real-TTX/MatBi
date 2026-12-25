using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Ai;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Tables;
using MatBi.Infrastructure.Workspaces;
using MatBi.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Ai;

/// <summary>What goes to the AI, and what MatBi takes from its answer. The AI is a function here; no test reaches a real one.</summary>
public sealed class ModelAiTests(TestApp app) : IClassFixture<TestApp>
{
    private readonly List<string> _sent = [];

    [SkippableFact]
    public async Task A_question_becomes_a_query_and_the_service_calculates_the_numbers()
    {
        TestApp.Need();
        var (world, sales, region, date) = await WorldAsync();
        Answer(new { query = new
        {
            measures = new[] { "m" + sales }, dimensions = new[] { new { column = "c" + region } }, filters = new[] { new { column = "c" + region, kind = "NotIn", values = new[] { "Süd" } } },
            period = new { column = "c" + date, kind = "ThisYear" }, compare = "PreviousYear", sort = new { by = "m" + sales, descending = true }, chart = "bar",
        } });
        var found = await app.WithAsync(sp => sp.GetRequiredService<ModelAi>().QuestionAsync(world.Owner, world.Workspace, "Umsatz je Region außer Süd, dieses Jahr gegen Vorjahr"));
        Assert.Equal(("bar", Compare.PreviousYear, new QuerySort(1, true), new QueryPeriod(date, PeriodKind.ThisYear)), (found.Chart, found.Query.Compare, found.Query.Sort, found.Query.Period));
        Assert.Equal(["Nord|88|50"], SalesWorld.Lines(await world.AskAsync(found.Query)));
        var run = await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().AiRuns.OrderByDescending(x => x.Id).FirstAsync());
        Assert.Equal((AiAction.Question, AiRunStatus.Done, world.Workspace), (run.Action, run.Status, run.WorkspaceId));
    }

    [SkippableFact]
    public async Task Whoever_is_limited_to_the_north_sends_and_gets_nothing_of_the_south()
    {
        TestApp.Need();
        var (world, sales, region, _) = await WorldAsync();
        var north = await world.ReaderAsync("North");
        await app.WithAsync(sp => sp.GetRequiredService<RowRuleService>().SaveAsync(world.Owner, world.Workspace, 0, new RowRuleForm(region, "p" + north.Id, ["Nord"], 0)));
        Answer(new { query = new { measures = new[] { "m" + sales }, dimensions = new[] { new { column = "c" + region } }, filters = new[] { new { column = "c" + region, kind = "In", values = new[] { "Süd", "Nord" } } } } });

        await AskAsync(north, world);
        Assert.DoesNotContain("Nord", Assert.Single(_sent), StringComparison.Ordinal); // values are not allowed yet, only names go out
        Assert.Contains("Umsatz", _sent[0], StringComparison.Ordinal);

        await AllowValuesAsync(world);
        var found = await AskAsync(north, world);
        Assert.Contains("Nord", _sent[1], StringComparison.Ordinal);
        Assert.Contains("Anna", _sent[1], StringComparison.Ordinal);
        Assert.DoesNotContain("Süd", _sent[1], StringComparison.Ordinal);
        Assert.DoesNotContain("Bert", _sent[1], StringComparison.Ordinal);
        Assert.Equal(["Nord|318"], SalesWorld.Lines(await world.AskAsync(found.Query, person: north))); // the AI asked for the south as well

        await AskAsync(world.Owner, world);
        Assert.Contains("Süd", _sent[2], StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task What_the_AI_makes_up_is_refused()
    {
        TestApp.Need();
        var (world, sales, region, _) = await WorldAsync();
        var amount = await world.ColumnAsync("Sales.Menge");
        await HideAsync(world, "Sales.Menge", "Geheimspalte");

        foreach (var made in new object[]
        {
            new { measures = new[] { "m999999" } },
            new { measures = new[] { "sum(Betrag)" } },
            new { measures = new[] { "m" + sales }, dimensions = new[] { new { column = "c" + amount } } }, // hidden
            new { measures = new[] { "m" + sales }, filters = new[] { new { column = "c" + amount, kind = "In", values = new[] { "1" } } } },
            new { measures = new[] { "m" + sales }, sort = new { by = "c" + amount } },
            new { measures = new[] { "m" + sales }, filters = new[] { new { column = "c" + region, kind = "or 1=1", values = new[] { "1" } } } },
            new { measures = "m" + sales },
        })
        {
            Answer(new { query = made });
            Assert.Equal("Ai.Question.Refused", await KeyAsync(AskAsync(world.Owner, world)));
        }

        Assert.DoesNotContain("Geheimspalte", string.Join("\n", _sent), StringComparison.Ordinal);
        Answer(new { query = (object?)null });
        Assert.Equal("Ai.Question.Unclear", await KeyAsync(AskAsync(world.Owner, world)));
        Answer(new { query = new { } });
        Assert.Equal("Ai.Question.Unclear", await KeyAsync(AskAsync(world.Owner, world)));
        app.Ai = _ => Envelope("{\"query\": {\"measures\": [");
        Assert.Equal("Ai.Failed", await KeyAsync(AskAsync(world.Owner, world)));
        Assert.Equal("Ai.Wish.Missing", await KeyAsync(app.WithAsync(sp => sp.GetRequiredService<ModelAi>().QuestionAsync(world.Owner, world.Workspace, " "))));
        await Assert.ThrowsAsync<NotFoundException>(async () => await AskAsync(await app.PersonAsync("AiForeign" + Guid.NewGuid().ToString("N")[..6]), world));
    }

    [SkippableFact]
    public async Task A_wish_becomes_a_formula_the_compiler_has_read_and_nobody_has_saved()
    {
        TestApp.Need();
        var (world, _, _, _) = await WorldAsync();
        Answer(new { formula = "sum([sales].[betrag]) / sum([Sales].[Menge])", name = "Preis" });
        Assert.Equal(new AiFormula("sum([Sales].[Betrag]) / sum([Sales].[Menge])", "Preis"), await FormulaAsync(world.Owner));
        Assert.Equal(["Umsatz"], (await app.WithAsync(sp => sp.GetRequiredService<ModelService>().MeasuresAsync(world.Owner, world.Workspace))).Select(x => x.Name));

        // a mistake goes back once, then the person hears of it
        var answers = new Queue<string>(["{\"formula\": \"sum([Sales].[Profit])\"}", "{\"formula\": \"[Umsatz] * 2\"}"]);
        _sent.Clear();
        app.Ai = request => Note(request, answers.Dequeue());
        Assert.Equal("[Umsatz] * 2", (await FormulaAsync(world.Owner)).Formula);
        Assert.Contains("There is no column", _sent[1], StringComparison.Ordinal);

        await HideAsync(world, "Sales.Menge", "Geheimspalte");
        _sent.Clear();
        foreach (var made in new[] { "sum([Sales].[Geheimspalte])", "select 1", "sum([Sales].[Betrag]); drop table x", "{c1}", "[Umsatz" })
        {
            Answer(new { formula = made });
            Assert.Equal("Ai.Formula.Refused", await KeyAsync(FormulaAsync(world.Owner)));
        }

        Answer(new { formula = (string?)null });
        Assert.Equal("Ai.Formula.Unclear", await KeyAsync(FormulaAsync(world.Owner)));
        Assert.DoesNotContain("Geheimspalte", _sent[0], StringComparison.Ordinal);
        await Assert.ThrowsAsync<ForbiddenException>(async () => await FormulaAsync(await world.ReaderAsync("Only")));

        Task<AiFormula> FormulaAsync(Person person) => app.WithAsync(sp => sp.GetRequiredService<ModelAi>().FormulaAsync(person, world.Workspace, 0, null, "Umsatz je Stück"));
    }

    [SkippableFact]
    public async Task Suggestions_are_checked_and_saved_by_nobody_but_the_person()
    {
        TestApp.Need();
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().AiRuns.ExecuteDeleteAsync());
        var world = await SalesWorld.MakeAsync(app, false);
        await AllowValuesAsync(world); // suggestions never need values
        await HideAsync(world, "Targets.RegionNr", "Geheimspalte");
        var (sale, customer, region, home, day, date, hidden) = (await world.ColumnAsync("Sales.KundeNr"), await world.ColumnAsync("Customers.Nr"), await world.ColumnAsync("Regions.Nr"), await world.ColumnAsync("Customers.Region"),
            await world.ColumnAsync("Sales.Datum"), await world.ColumnAsync("Calendar.Date"), await world.ColumnAsync("Targets.Geheimspalte"));
        object Line(long from, long to) => new { from = "c" + from, to = "c" + to };
        Answer(new { relationships = new[] { Line(customer, sale), Line(home, region), Line(day, date), Line(day, date), Line(sale, region), Line(hidden, region), Line(999999, region), Line(day, region) } });
        var found = await app.WithAsync(sp => sp.GetRequiredService<ModelAi>().RelationshipsAsync(world.Owner, world.Workspace));
        // the first was the wrong way round, the fifth would make a second way to the regions, the others are doubled, hidden, made up or of another type
        Assert.Equal([(sale, customer), (home, region), (day, date)], found.Select(x => (x.FromColumnId, x.ToColumnId)));
        Assert.Empty(await app.WithAsync(sp => sp.GetRequiredService<ModelService>().RelationshipsAsync(world.Owner, world.Workspace)));

        var (amount, sales) = (await world.ColumnAsync("Sales.Betrag"), await world.TableAsync("Sales"));
        await world.MeasureAsync("Umsatz", MeasureKind.Sum, "Sales.Betrag");
        object Measure(string name, string kind, string of) => new { name, kind, of };
        Answer(new { measures = new[] { Measure("Verkauft", "Sum", "c" + amount), Measure("umsatz", "Average", "c" + amount), Measure("Schnitt", "Average", "c" + amount), Measure("Verkäufe", "Count", "t" + sales), Measure("Kunden", "Sum", "c" + await world.ColumnAsync("Customers.Kunde")),
            Measure("Böse", "Formula", "c" + amount), Measure("X", "Sum", "c" + hidden), Measure("[Y]", "Count", "t" + sales) } });
        var measures = await app.WithAsync(sp => sp.GetRequiredService<ModelAi>().MeasuresAsync(world.Owner, world.Workspace));
        Assert.Equal([("Schnitt", MeasureKind.Average, 2), ("Verkäufe", MeasureKind.Count, 0)], measures.Select(x => (x.Name!, x.Kind, x.Decimals)));
        Assert.Single(await app.WithAsync(sp => sp.GetRequiredService<ModelService>().MeasuresAsync(world.Owner, world.Workspace)));
        Assert.All(_sent, x => Assert.DoesNotContain("Geheimspalte", x, StringComparison.Ordinal));
        Assert.All(_sent, x => Assert.DoesNotContain("Anna", x, StringComparison.Ordinal));

        Answer(new { measures = Array.Empty<object>() });
        Assert.Equal("Ai.Model.Nothing", await KeyAsync(app.WithAsync(sp => sp.GetRequiredService<ModelAi>().MeasuresAsync(world.Owner, world.Workspace))));
        var reader = await world.ReaderAsync("Looks");
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<ModelAi>().MeasuresAsync(reader, world.Workspace)));
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<ModelAi>().RelationshipsAsync(reader, world.Workspace)));
    }

    [SkippableFact]
    public async Task A_dashboard_is_drafted_checked_like_any_other_and_never_with_SQL_or_hidden_columns()
    {
        TestApp.Need();
        var (world, sales, region, date) = await WorldAsync();
        var (menge, customer, target) = (await world.ColumnAsync("Sales.Menge"), await world.ColumnAsync("Customers.Kunde"), await world.ColumnAsync("Targets.Betrag"));
        await HideAsync(world, "Targets.Betrag", "Geheimspalte");
        object Good(string by) => new { dashboard = new
        {
            name = "Verkauf", @new = new[] { new { id = "n1", kind = "Sum", of = "c" + menge, name = "Stück" }, new { id = "n2", kind = "Average", of = "c" + menge, name = "Nie gebraucht" } },
            tiles = new object[]
            {
                new { kind = "Number", measures = new[] { "m" + sales }, compare = "PreviousYear", trend = "c" + date },
                new { kind = "Number", measures = new[] { "n1" } },
                new { kind = "Line", measures = new[] { "m" + sales }, rows = new[] { new { column = "c" + date, step = "Month" } } },
                new { kind = "Ring", measures = new[] { "m" + sales }, rows = new[] { new { column = by } }, top = 5 },
                new { kind = "Table", title = "Kunden", measures = new[] { "m" + sales, "n1" }, rows = new[] { new { column = "c" + customer } } },
            },
            filters = new[] { "c" + date, "c" + region },
        } };

        Answer(Good("c" + region));
        var draft = await DraftAsync(world.Owner, "Verkauf je Region");
        Assert.Equal("Verkauf", draft.Name);
        var tiles = draft.Document.Pages[0].Tiles;
        Assert.Equal([(TileKind.Number, 0, 0, 6), (TileKind.Number, 6, 0, 6), (TileKind.Line, 0, 3, 8), (TileKind.Ring, 8, 3, 4), (TileKind.Table, 0, 10, 12)], tiles.Select(x => (x.Kind, x.X, x.Y, x.W)));
        Assert.Equal((Compare.PreviousYear, new QueryDimension(date, TimeGranularity.Month)), (tiles[0].Compare, tiles[0].Trend));
        Assert.Equal([(FilterControl.Period, date), (FilterControl.List, region)], draft.Document.Filters.Select(x => (x.Kind, x.Column)));
        Assert.Equal("Stück", Assert.Single(draft.New).Form.Name); // what no tile uses is not proposed
        Assert.Equal(draft.New[0].Id, tiles[1].Measures[0]);
        Assert.Equal(["Umsatz"], await NamesAsync()); // nobody has confirmed anything yet

        // the time of the wish is where the date begins, also when the answer offers no date to choose from
        Assert.Empty(draft.Document.Filters[0].Start);
        object Timed(object period, params string[] choose) => new { dashboard = new { tiles = new[] { new { kind = "Line", measures = new[] { "m" + sales }, rows = new[] { new { column = "c" + date, step = "Month" } } } }, period, filters = choose } };
        Answer(Timed(new { kind = "ThisYear" }, "c" + date, "c" + region));
        Assert.Equal([(FilterControl.Period, date, "ThisYear"), (FilterControl.List, region, "")], await FiltersAsync());
        Answer(Timed(new { kind = "Between", from = "2026-01-01", to = "2026-03-31" }, "c" + region));
        Assert.Equal([(FilterControl.Period, date, "2026-01-01..2026-03-31"), (FilterControl.List, region, "")], await FiltersAsync());
        Answer(Timed(new { kind = "Someday" }, "c" + date));
        Assert.Equal("Ai.Dashboard.Refused", await KeyAsync(DraftAsync(world.Owner, "Verkauf irgendwann")));
        _sent.Clear();
        Answer(Good("c" + region));
        await DraftAsync(world.Owner, "Verkauf je Region");
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().AiRuns.ExecuteDeleteAsync()); // the limit per minute is that of a person

        // without a tick the measure is not made and its tiles are missing; with nothing left there is no dashboard and no measure
        var without = await TakeAsync(draft, []);
        Assert.Equal([(TileKind.Number, 12), (TileKind.Line, 8), (TileKind.Ring, 4)], (await DraftOfAsync(without)).Tiles.Select(x => (x.Kind, x.W))); // no gaps
        var only = draft with { Document = draft.Document with { Pages = [draft.Document.Pages[0] with { Tiles = [tiles[1]] }] } };
        Assert.Equal("Dashboard.NoTilesLeft", await KeyAsync(TakeAsync(only, [])));
        Assert.Equal(["Umsatz"], await NamesAsync());
        await Assert.ThrowsAsync<ForbiddenException>(async () =>
        {
            var reader = await world.ReaderAsync("Take");
            await app.WithAsync(sp => sp.GetRequiredService<DraftService>().CreateAsync(reader, world.Workspace, new DashboardForm("x", null, 0), draft.Document, draft.New, [draft.New[0].Id]));
        });

        var id = await TakeAsync(draft, [draft.New[0].Id]);
        Assert.Equal(["Stück", "Umsatz"], await NamesAsync());
        var pieces = (await app.WithAsync(sp => sp.GetRequiredService<ModelService>().MeasuresAsync(world.Owner, world.Workspace))).Single(x => x.Name == "Stück").Id;
        Assert.Equal(pieces, (await DraftOfAsync(id)).Pages[0].Tiles[1].Measures[0]);
        Assert.Equal(1, await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().PublishAsync(world.Owner, world.Workspace, id, 1)));
        Assert.DoesNotContain("Nord", Assert.Single(_sent), StringComparison.Ordinal); // values only with the switch
        Assert.DoesNotContain("Geheimspalte", _sent[0], StringComparison.Ordinal);

        // a mistake goes back once; when it stays, the tile is left out, and when nothing is left the person hears of it
        var answers = new Queue<string>([JsonSerializer.Serialize(Good("c999999")), JsonSerializer.Serialize(Good("c" + target))]);
        _sent.Clear();
        app.Ai = request => Note(request, answers.Dequeue());
        Assert.Equal(["Number", "Number", "Line", "Table"], (await DraftAsync(world.Owner, "Verkauf")).Document.Pages[0].Tiles.Select(x => x.Kind.ToString()));
        Assert.True(_sent.Count == 2 && _sent[1].Contains("c999999", StringComparison.Ordinal));
        foreach (var made in new object[]
        {
            new { tiles = new[] { new { kind = "Bar", measures = new[] { "select 1" }, rows = new[] { new { column = "c" + region } } } } }, new { tiles = new[] { new { kind = "Number", measures = new[] { "m999999" } } } },
            new { tiles = new[] { new { kind = "Text", text = "<b>Hallo</b>" } } }, new { tiles = Array.Empty<object>() }, new { @new = new[] { new { id = "n1", kind = "Formula", of = "c" + menge } }, tiles = new[] { new { kind = "Number", measures = new[] { "n1" } } } },
            new { tiles = new[] { new { kind = "Number", measures = new[] { "m" + sales } } }, filters = new[] { "c" + target } },
        })
        {
            Answer(new { dashboard = made });
            Assert.Equal("Ai.Dashboard.Refused", await KeyAsync(DraftAsync(world.Owner, "Verkauf")));
        }

        Answer(new { dashboard = (object?)null });
        Assert.Equal("Ai.Dashboard.Unclear", await KeyAsync(DraftAsync(world.Owner, "Wetter")));
        Assert.Equal("Ai.Wish.Missing", await KeyAsync(DraftAsync(world.Owner, " ")));
        await Assert.ThrowsAsync<ForbiddenException>(async () => await DraftAsync(await world.ReaderAsync("Draft"), "Verkauf"));
        Assert.Equal(2, (await app.WithAsync(sp => sp.GetRequiredService<ModelService>().MeasuresAsync(world.Owner, world.Workspace))).Count);

        // from a table no sentence is needed; the page asks before it saves anything and then leads to the editor
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().AiRuns.ExecuteDeleteAsync());
        Answer(Good("c" + region));
        using var browser = await app.SignInAsync(world.Owner.Email);
        var count = await BoardsAsync();
        var asked = await (await TestApp.SendAsync(browser, $"/w/{world.Workspace}/dashboards/draft", ("Table", $"{await world.TableAsync("Sales")}"))).Content.ReadAsStringAsync();
        Assert.Equal(count, await BoardsAsync());
        var proposal = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(asked, "name=\"Proposal\" value=\"([^\"]+)\"").Groups[1].Value);
        var taken = await TestApp.SendAsync(browser, $"/w/{world.Workspace}/dashboards/draft?handler=Take", ("Proposal", proposal), ("Name", "Vom Browser"));
        Assert.Matches($"^/w/{world.Workspace}/dashboards/[0-9]+/edit$", taken.Headers.Location?.ToString() ?? "");
        Assert.Contains("mat-alert--danger", await (await TestApp.SendAsync(browser, $"/w/{world.Workspace}/dashboards/draft?handler=Take", ("Proposal", "{\"document\":null}"), ("Name", "x"))).Content.ReadAsStringAsync(), StringComparison.Ordinal);
        app.Ai = _ => Envelope("{");
        Assert.Contains("mat-alert--danger", await (await TestApp.SendAsync(browser, $"/w/{world.Workspace}/dashboards/draft", ("Wish", "Verkauf"))).Content.ReadAsStringAsync(), StringComparison.Ordinal);

        async Task<IEnumerable<(FilterControl, long, string)>> FiltersAsync() => (await DraftAsync(world.Owner, "Verkauf in dieser Zeit")).Document.Filters.Select(x => (x.Kind, x.Column, string.Join("|", x.Start)));
        Task<AiDashboard> DraftAsync(Person person, string wish) => app.WithAsync(sp => sp.GetRequiredService<ModelAi>().DashboardAsync(person, world.Workspace, null, wish));
        Task<long> TakeAsync(AiDashboard one, long[] ticked) => app.WithAsync(sp => sp.GetRequiredService<DraftService>().CreateAsync(world.Owner, world.Workspace, new DashboardForm("Verkauf", null, 0), one.Document, one.New, ticked));
        async Task<DashboardDocument> DraftOfAsync(long board) => (await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().DraftAsync(world.Owner, world.Workspace, board))).Document;
        async Task<IEnumerable<string>> NamesAsync() => (await app.WithAsync(sp => sp.GetRequiredService<ModelService>().MeasuresAsync(world.Owner, world.Workspace))).Select(x => x.Name).Order();
        async Task<int> BoardsAsync() => (await app.WithAsync(sp => sp.GetRequiredService<DashboardService>().ListAsync(world.Owner, world.Workspace))).Count;
    }

    [SkippableFact]
    public async Task Column_types_are_proposed_only_when_every_value_fits_and_changed_only_when_confirmed()
    {
        TestApp.Need();
        var (world, _, _, _) = await WorldAsync();
        await world.LoadAsync("Post", "PLZ;Eingang;Ort\n80331;so um 2026-01-05;Geheimstadt\n10115;2026-02-01;Berlin\n");
        var (table, code, day, city) = (await world.TableAsync("Post"), await world.ColumnAsync("Post.PLZ"), await world.ColumnAsync("Post.Eingang"), await world.ColumnAsync("Post.Ort"));
        _sent.Clear();
        Answer(new { columns = new object[] { new { column = "c" + code, type = "Text", notation = "Automatic" }, new { column = "c" + day, type = "Date", notation = "German" }, new { column = "c" + city, type = "Whole" }, new { column = "c999999", type = "Text" }, new { column = "c" + city, type = "Nonsense" } } });
        var found = Assert.Single(await app.WithAsync(sp => sp.GetRequiredService<ModelAi>().ColumnTypesAsync(world.Owner, world.Workspace, table)));
        Assert.Equal((code, ColumnType.Whole, ColumnType.Text), (found.Column, found.Before, found.Type)); // "so um 2026-01-05" is no date, a town no number
        Assert.DoesNotContain("Geheimstadt", Assert.Single(_sent), StringComparison.Ordinal);
        Assert.Equal(ColumnType.Whole, await TypeAsync());

        using var browser = await app.SignInAsync(world.Owner.Email);
        var page = $"/w/{world.Workspace}/tables/{table}/columns";
        Assert.Contains($"value=\"{code}:Text:Automatic\"", await (await TestApp.SendAsync(browser, page + "?handler=Suggest")).Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(ColumnType.Whole, await TypeAsync());
        await TestApp.SendAsync(browser, page + "?handler=Apply", ("Pick", $"{code}:Text:Automatic"));
        Assert.Equal(ColumnType.Text, await TypeAsync());

        var reader = await world.ReaderAsync("Types");
        await Assert.ThrowsAsync<ForbiddenException>(() => app.WithAsync(sp => sp.GetRequiredService<ModelAi>().ColumnTypesAsync(reader, world.Workspace, table)));

        async Task<ColumnType> TypeAsync() => (await app.WithAsync(sp => sp.GetRequiredService<TableService>().ColumnsAsync(world.Owner, world.Workspace, table))).Single(x => x.Id == code).Type;
    }

    private Task HideAsync(SalesWorld world, string name, string after) => app.WithAsync(async sp =>
    {
        var (table, id) = (await world.TableAsync(name.Split('.')[0]), await world.ColumnAsync(name));
        var column = (await sp.GetRequiredService<TableService>().ColumnsAsync(world.Owner, world.Workspace, table)).Single(x => x.Id == id);
        await sp.GetRequiredService<TableService>().SaveColumnAsync(world.Owner, world.Workspace, table, id, new ColumnForm(after, column.Type, default, column.Version, true));
    });

    private async Task<(SalesWorld World, long Sales, long Region, long Date)> WorldAsync()
    {
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().AiRuns.ExecuteDeleteAsync()); // the limit per minute is that of a person
        var world = await SalesWorld.MakeAsync(app);
        return (world, await world.MeasureAsync("Umsatz", MeasureKind.Sum, "Sales.Betrag"), await world.ColumnAsync("Regions.Name"), await world.ColumnAsync("Calendar.Date"));
    }

    private Task<AiQuestion> AskAsync(Person person, SalesWorld world) => app.WithAsync(sp => sp.GetRequiredService<ModelAi>().QuestionAsync(person, world.Workspace, "Wie viel war es?"));

    private Task AllowValuesAsync(SalesWorld world) => app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Workspaces.Where(x => x.Id == world.Workspace).ExecuteUpdateAsync(x => x.SetProperty(y => y.AiSeesValues, true)));

    private void Answer(object answer) => app.Ai = request => Note(request, JsonSerializer.Serialize(answer));

    private string Note(HttpRequestMessage request, string answer)
    {
        using var body = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
        _sent.Add(string.Join("\n", body.RootElement.GetProperty("messages").EnumerateArray().Select(x => x.GetProperty("content").GetString())));
        return Envelope(answer);
    }

    private static string Envelope(string text) => JsonSerializer.Serialize(new { model = "m", choices = new[] { new { message = new { content = text }, finish_reason = "stop" } }, usage = new { prompt_tokens = 20, completion_tokens = 10 } });

    private static async Task<string> KeyAsync(Task work) => (await Assert.ThrowsAsync<RuleException>(() => work)).Key;
}
