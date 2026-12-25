using MatBi.Core;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Tables;
using MatBi.Tests.Support;
using MatBi.Web.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Model;

/// <summary>Numbers that were added up by hand, from the rows in <see cref="SalesWorld"/>.</summary>
public sealed class QueryTests(TestApp app) : IClassFixture<TestApp>
{
    [SkippableFact]
    public async Task Measures_reach_dimensions_over_two_relationships_and_two_facts_lie_side_by_side()
    {
        TestApp.Need();
        var world = await SalesWorld.MakeAsync(app);
        var sales = await world.MeasureAsync("Umsatz", MeasureKind.Sum, "Sales.Betrag");
        var target = await world.MeasureAsync("Ziel", MeasureKind.Sum, "Targets.Betrag");
        var share = await world.MeasureAsync("Erreichung", MeasureKind.Ratio, above: sales, below: target);
        var price = await world.MeasureAsync("Preis", MeasureKind.Formula, table: "Sales", formula: "sum([Betrag]) / sum([Menge])");
        var rows = await world.MeasureAsync("Verkäufe", MeasureKind.Count, table: "Sales");
        var people = await world.MeasureAsync("Kunden", MeasureKind.DistinctCount, "Sales.KundeNr");
        var highest = await world.MeasureAsync("Höchster", MeasureKind.Maximum, "Sales.Betrag");
        var gap = await world.MeasureAsync("Lücke", MeasureKind.Formula, formula: "[Ziel] - [Umsatz]");
        var (region, month, date) = (await world.ColumnAsync("Regions.Name"), new QueryDimension(await world.ColumnAsync("Calendar.Date"), TimeGranularity.Month), await world.ColumnAsync("Calendar.Date"));

        var all = await world.AskAsync(new DataQuery { Measures = [sales, target, share, price, rows, people, highest], Dimensions = [new(region)], Total = true });
        // Nord 318 of 150, 13 pieces; Süd 97 of 500, 8 pieces
        Assert.Equal(["Nord|318|150|2.12|24.4615|7|2|100", "Süd|97|500|0.194|12.125|3|1|55"], SalesWorld.Lines(all));
        Assert.Equal("415|650|0.6385|19.7619|10|3|100", SalesWorld.Line(all.Total!)); // the total is calculated, not added up

        var year = new QueryPeriod(date, PeriodKind.ThisYear);
        var months = await world.AskAsync(new DataQuery { Measures = [sales, target, gap], Dimensions = [month], Period = year });
        Assert.Equal(["2026-01-01|33|300|267", "2026-02-01|-|50|50", "2026-03-01|132|300|168"], SalesWorld.Lines(months));
        var both = await world.AskAsync(new DataQuery { Measures = [sales], Dimensions = [month, new(region)], Period = year });
        Assert.Equal(["2026-01-01|Nord|11", "2026-01-01|Süd|22", "2026-02-01|Nord|-", "2026-02-01|Süd|-", "2026-03-01|Nord|77", "2026-03-01|Süd|55"], SalesWorld.Lines(both));

        var first = await world.AskAsync(new DataQuery { Measures = [sales], Dimensions = [new(await world.ColumnAsync("Customers.Kunde"))], Limit = 1, Sort = new QuerySort(1, false) });
        Assert.Equal(["Bert|97"], SalesWorld.Lines(first));
        Assert.True(first.More);
        Assert.Equal(["Nord|1", "Süd|1"], SalesWorld.Lines(await world.AskAsync(new DataQuery
        {
            Measures = [rows], Dimensions = [new(region)], Filters = [new(await world.ColumnAsync("Sales.Betrag"), FilterKind.AtLeast, ["44"]), new(date, FilterKind.AtLeast, ["2026-01-01"])],
        })));
        Assert.Equal(["Nord", "Süd"], SalesWorld.Lines(await world.AskAsync(new DataQuery { Dimensions = [new(region)] })));
        Assert.Equal(["Süd|97"], SalesWorld.Lines(await world.AskAsync(new DataQuery { Measures = [sales], Dimensions = [new(region)], Filters = [new(region, FilterKind.NotIn, ["Nord' or 1=1 --", "Nord"])] })));
    }

    [SkippableFact]
    public async Task Comparisons_look_back_by_the_calendar()
    {
        TestApp.Need();
        var world = await SalesWorld.MakeAsync(app);
        var sales = await world.MeasureAsync("Umsatz", MeasureKind.Sum, "Sales.Betrag");
        var people = await world.MeasureAsync("Kunden", MeasureKind.DistinctCount, "Sales.KundeNr");
        var date = await world.ColumnAsync("Calendar.Date");
        QueryDimension month = new(date, TimeGranularity.Month), day = new(date, TimeGranularity.Day);
        QueryPeriod Between(string from, string to) => new(date, PeriodKind.Between, DateOnly.Parse(from), DateOnly.Parse(to));

        // a running year stops at the same day in both years: the 31st of March and the 10th of April are left out
        var running = await world.AskAsync(new DataQuery { Measures = [sales], Dimensions = [month], Period = new(date, PeriodKind.ThisYear), Compare = Compare.PreviousYear, Total = true });
        Assert.Equal(["2026-01-01|33|30", "2026-02-01|-|40", "2026-03-01|77|-"], SalesWorld.Lines(running));
        Assert.Equal("110|70", SalesWorld.Line(running.Total!));

        // leap year: the 29th of February belongs to the February before, but to no day of 2025
        var whole = await world.AskAsync(new DataQuery { Measures = [sales], Dimensions = [month], Period = Between("2025-01-01", "2025-04-30"), Compare = Compare.PreviousYear });
        Assert.Equal(["2025-01-01|30|-", "2025-02-01|40|100", "2025-03-01|-|-", "2025-04-01|80|-"], SalesWorld.Lines(whole));
        var days = await world.AskAsync(new DataQuery { Measures = [sales], Dimensions = [day], Period = Between("2025-02-27", "2025-03-01"), Compare = Compare.PreviousYear });
        Assert.Equal(["2025-02-27|-|-", "2025-02-28|40|-", "2025-03-01|-|-"], SalesWorld.Lines(days));

        // the month before a missing month is not the last one with rows
        var steps = await world.AskAsync(new DataQuery { Measures = [sales], Dimensions = [month], Compare = Compare.PreviousPeriod, Filters = [new(date, FilterKind.AtLeast, ["2025-12-01"])] }, "2026-04-15");
        Assert.Equal(["2026-01-01|33|-", "2026-02-01|-|33", "2026-03-01|132|-"], SalesWorld.Lines(steps));

        // February against January: whole months, or the same days while it runs
        var february = new DataQuery { Measures = [sales], Period = new(date, PeriodKind.ThisMonth), Compare = Compare.PreviousPeriod };
        Assert.Equal(["40|30"], SalesWorld.Lines(await world.AskAsync(february, "2025-02-28")));
        Assert.Equal(["-|10"], SalesWorld.Lines(await world.AskAsync(february, "2025-02-20")));

        // since the first of January, also for what cannot be added up
        var far = await world.AskAsync(new DataQuery { Measures = [sales, people], Dimensions = [month], Period = new(date, PeriodKind.ThisYear), Compare = Compare.YearToDate, Total = true });
        Assert.Equal(["2026-01-01|33|2|33|2", "2026-02-01|-|-|33|2", "2026-03-01|132|3|165|3"], SalesWorld.Lines(far));
        var across = await world.AskAsync(new DataQuery { Measures = [sales], Dimensions = [month], Period = Between("2025-03-01", "2026-01-31"), Compare = Compare.YearToDate });
        Assert.Equal(["2025-03-01|-|70", "2025-04-01|80|150"], SalesWorld.Lines(across)[..2]);
        Assert.Equal("2026-01-01|33|33", SalesWorld.Lines(across)[^1]);
        Assert.Equal("Query.NeedsPeriod", (await Assert.ThrowsAsync<RuleException>(() => world.AskAsync(new DataQuery { Measures = [sales], Compare = Compare.PreviousYear }))).Key);
    }

    [SkippableFact]
    public async Task Doubtful_relationships_are_refused()
    {
        TestApp.Need();
        var world = await SalesWorld.MakeAsync(app, false);
        var sales = await world.MeasureAsync("Umsatz", MeasureKind.Sum, "Sales.Betrag");
        var region = new QueryDimension(await world.ColumnAsync("Regions.Name"));
        var byRegion = new DataQuery { Measures = [sales], Dimensions = [region] };
        Assert.Equal("Query.NoPath", await KeyAsync(world.AskAsync(byRegion)));
        Assert.Equal("Join.KeyTwice", await KeyAsync(world.ConnectAsync("Customers.Region", "Sales.KundeNr")));
        Assert.Equal("Join.KeyTypes", await KeyAsync(world.ConnectAsync("Sales.KundeNr", "Customers.Kunde")));
        var first = await world.ConnectAsync("Sales.KundeNr", "Customers.Nr");
        await world.ConnectAsync("Customers.Region", "Regions.Nr");
        Assert.Equal("Join.Circle", await KeyAsync(world.ConnectAsync("Regions.Nr", "Customers.Nr")));
        Assert.Equal(["Nord|318", "Süd|97"], SalesWorld.Lines(await world.AskAsync(byRegion)));

        // a second way is not guessed
        var second = await world.ConnectAsync("Sales.Menge", "Regions.Nr");
        Assert.Equal("Query.TwoPaths", await KeyAsync(world.AskAsync(byRegion)));
        await app.WithAsync(sp => sp.GetRequiredService<ModelService>().DeleteRelationshipAsync(world.Owner, world.Workspace, second));

        // an import that brings a key twice must not double the numbers
        await world.ReloadAsync("Customers", SalesWorld.Customers + "10;Anna B;1\n");
        Assert.Equal("Query.KeyTwice", await KeyAsync(world.AskAsync(byRegion)));
        Assert.Equal("Join.KeyTwice", (await app.WithAsync(sp => sp.GetRequiredService<ModelService>().RelationshipsAsync(world.Owner, world.Workspace))).Single(x => x.Id == first).Problem);
        await world.ReloadAsync("Customers", SalesWorld.Customers);
        Assert.Equal(["Nord|318", "Süd|97"], SalesWorld.Lines(await world.AskAsync(byRegion)));
        Assert.Equal("Query.Unknown", await KeyAsync(world.AskAsync(new DataQuery { Measures = [987654] })));
    }

    [SkippableFact]
    public async Task Formulas_are_checked_and_survive_new_names()
    {
        TestApp.Need();
        var world = await SalesWorld.MakeAsync(app);
        var (table, column) = (await world.TableAsync("Sales"), await world.ColumnAsync("Sales.Menge"));
        Task<long> Calculate(string name, string formula, long id = 0, uint version = 0) => app.WithAsync(sp => sp.GetRequiredService<ModelService>().SaveColumnAsync(world.Owner, world.Workspace, table, id, new FormulaColumnForm(name, formula, false, version)));
        var price = await Calculate("Preis", "round([Betrag] / ([Menge] - 1), 1)");
        await Calculate("Größe", "if([Preis] >= 20 and not isempty([Preis]), \"groß\", 'klein') & \" \" & year([Datum])");
        var rows = await app.WithAsync(sp => sp.GetRequiredService<TableService>().RowsAsync(world.Owner, world.Workspace, table, 1));
        Assert.Equal([null, 20m, "groß 2025", 13.3m, 13.8m], [rows.Rows[0][4], rows.Rows[2][4], rows.Rows[2][5], rows.Rows[3][4], rows.Rows[9][4]]); // divided by zero is nothing
        Assert.Equal(44m, (await app.WithAsync(sp => sp.GetRequiredService<TableService>().RowsAsync(world.Owner, world.Workspace, table, 1, price, true))).Rows[0][4]);

        var size = await world.MeasureAsync("Preise", MeasureKind.Sum, "Sales.Preis");
        var share = await world.MeasureAsync("Anteil", MeasureKind.Formula, table: "Sales", formula: "sum(if([Größe] = 'groß 2026', [Betrag], 0)) / sum([Betrag])");
        Assert.Equal(["107.6|0.106"], SalesWorld.Lines(await world.AskAsync(new DataQuery { Measures = [size, share] })));

        var view = (await app.WithAsync(sp => sp.GetRequiredService<TableService>().ColumnsAsync(world.Owner, world.Workspace, table))).Single(x => x.Id == column);
        await app.WithAsync(sp => sp.GetRequiredService<TableService>().SaveColumnAsync(world.Owner, world.Workspace, table, column, new ColumnForm("Stück", null, Notation.Automatic, view.Version)));
        Assert.Equal("round([Betrag] / ([Stück] - 1), 1)", (await app.WithAsync(sp => sp.GetRequiredService<TableService>().ColumnsAsync(world.Owner, world.Workspace, table))).Single(x => x.Id == price).Formula);

        foreach (var (formula, key) in new[]
        {
            ("", "Formula.Missing"), ("[Betrag", "Formula.Bracket"), ("[Fehlt]", "Formula.Column"), ("sum([Betrag])", "Formula.OnlyMeasure"), ("[Betrag] + 'a'", "Formula.NeedsNumber"), ("pg_sleep(9)", "Formula.Function"),
            ("[Betrag]; drop table x", "Formula.Sign"), ("(1 + 2", "Formula.Parenthesis"), ("{c1}", "Formula.Sign"), ("1.2.3", "Formula.Number"), ("[Datum] > 'gestern'", "Formula.Day"), ("round(1, 2, 3)", "Formula.Arguments"),
            (new string('(', 100) + "1" + new string(')', 100), "Formula.Deep"),
        })
        {
            Assert.Equal((formula, key), (formula, await KeyAsync(Calculate("Neu", formula))));
        }

        Assert.Equal("Formula.Circle", await KeyAsync(Calculate("Preis", "length([Größe])", price)));
        Assert.Equal("Formula.TwoTables", await KeyAsync(world.MeasureAsync("X", MeasureKind.Formula, formula: "sum([Sales].[Betrag] * [Targets].[RegionNr])")));
        Assert.Equal("Formula.ColumnOutside", await KeyAsync(world.MeasureAsync("X", MeasureKind.Formula, table: "Sales", formula: "[Betrag] * 2")));
        Assert.Equal("Formula.Nested", await KeyAsync(world.MeasureAsync("X", MeasureKind.Formula, table: "Sales", formula: "sum(sum([Betrag]))")));
        var circle = await world.MeasureAsync("Kreis", MeasureKind.Formula, formula: "[Preise] + 1");
        var form = new MeasureForm("Preise", null, MeasureKind.Formula, null, null, null, null, "[Kreis] + 1", NumberFormat.Plain, 0, null, (await app.WithAsync(sp => sp.GetRequiredService<ModelService>().OpenMeasureAsync(world.Owner, world.Workspace, size))).Version);
        Assert.Equal("Formula.Circle", await KeyAsync(app.WithAsync(sp => sp.GetRequiredService<ModelService>().SaveMeasureAsync(world.Owner, world.Workspace, size, form))));
        Assert.Equal("Rule.InUse", await KeyAsync(app.WithAsync(sp => sp.GetRequiredService<ModelService>().DeleteMeasureAsync(world.Owner, world.Workspace, size))));
        Assert.Equal("Rule.MeasureName", await KeyAsync(world.MeasureAsync("Kreis", MeasureKind.Count, table: "Sales")));
        Assert.True(circle > 0);
    }

    [SkippableFact]
    public async Task Calculated_tables_follow_their_sources()
    {
        TestApp.Need();
        var world = await SalesWorld.MakeAsync(app);
        var sales = await world.MeasureAsync("Umsatz", MeasureKind.Sum, "Sales.Betrag");
        var query = new DataQuery { Measures = [sales], Dimensions = [new(await world.ColumnAsync("Regions.Name")), new(await world.ColumnAsync("Calendar.Date"), TimeGranularity.Year)] };
        var id = await app.WithAsync(sp => sp.GetRequiredService<CalculatedTableService>().SaveAsync(world.Owner, world.Workspace, 0, new CalculatedForm("Jahre", null, query, 0)));
        Assert.Equal(["Nord;01/01/2024;100", "Süd;01/01/2024;", "Nord;01/01/2025;130", "Süd;01/01/2025;20", "Nord;01/01/2026;88", "Süd;01/01/2026;77"], await RowsAsync());

        // a table made of the calculated one, and both follow the next import
        var highest = await world.MeasureAsync("Bestes Jahr", MeasureKind.Maximum, "Jahre.Umsatz");
        var best = new DataQuery { Measures = [highest], Dimensions = [new(await world.ColumnAsync("Jahre.Name"))] };
        var second = await app.WithAsync(sp => sp.GetRequiredService<CalculatedTableService>().SaveAsync(world.Owner, world.Workspace, 0, new CalculatedForm("Beste", null, best, 0)));
        await world.ReloadAsync("Sales", SalesWorld.Sales + "2026-04-01;12;1000;1\n");
        await app.WithAsync(sp => sp.GetRequiredService<CalculatedTableService>().RefreshDueAsync(default));
        Assert.Equal("Nord;01/01/2026;1088", (await RowsAsync())[4]);
        Assert.Equal(1088m, (await app.WithAsync(sp => sp.GetRequiredService<TableService>().RowsAsync(world.Owner, world.Workspace, second, 1))).Rows[0][1]);

        var version = (await app.WithAsync(sp => sp.GetRequiredService<CalculatedTableService>().OpenAsync(world.Owner, world.Workspace, id))).Version;
        Assert.Equal("Join.Circle", await KeyAsync(app.WithAsync(sp => sp.GetRequiredService<CalculatedTableService>().SaveAsync(world.Owner, world.Workspace, id, new CalculatedForm("Jahre", null, new DataQuery { Measures = [highest] }, version)))));
        Assert.Equal("Rule.InUse", await KeyAsync(app.WithAsync(sp => sp.GetRequiredService<TableService>().DeleteAsync(world.Owner, world.Workspace, id))));

        async Task<string[]> RowsAsync() => [.. (await app.WithAsync(sp => sp.GetRequiredService<TableService>().RowsAsync(world.Owner, world.Workspace, id, 1))).Rows
            .Select(x => string.Join(";", x.Select(y => Convert.ToString(y, System.Globalization.CultureInfo.InvariantCulture))))];
    }

    [SkippableFact]
    public async Task A_table_that_is_blocked_says_so_instead_of_failing()
    {
        TestApp.Need();
        var world = await SalesWorld.MakeAsync(app, false);
        var table = await world.TableAsync("Sales");
        var measure = await world.MeasureAsync("Umsatz", MeasureKind.Sum, "Sales.Betrag");
        await app.WithAsync(async sp =>
        {
            var db = sp.GetRequiredService<MatBiDbContext>();
            var physical = await db.DataTables.Where(x => x.Id == table).Select(x => x.Physical).SingleAsync();
            await using var transaction = await db.Database.BeginTransactionAsync();
#pragma warning disable EF1002 // the name is one MatBi made
            await db.Database.ExecuteSqlRawAsync($"lock table data.\"{physical}\" in access exclusive mode");
#pragma warning restore EF1002
            var rows = app.WithAsync(x => x.GetRequiredService<TableService>().RowsAsync(world.Owner, world.Workspace, table, 1));
            Assert.Equal("Query.TooSlow", await KeyAsync(world.AskAsync(new DataQuery { Measures = [measure] })));
            Assert.Equal("Table.TooSlow", (await rows).Problem);
        });
    }

    /// <summary>A list with several choices posts them with a comma and a space.</summary>
    [Fact]
    public void Several_measures_are_read_from_the_address()
    {
        var chosen = new QuerySelection(new Catalog([], []), [new("m", "3, 12,4")]);
        Assert.Equal([3L, 12L, 4L], chosen.Query().Measures);
    }

    private static async Task<string> KeyAsync(Task work) => (await Assert.ThrowsAsync<RuleException>(() => work)).Key;
}
