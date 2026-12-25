using System.Globalization;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Model;
using MatBi.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Dashboards;

/// <summary>What the tiles show. Every number here is calculated by hand from the rows in <see cref="SalesWorld"/>; the day is the 30th of March 2026.</summary>
public sealed class TileTests(TestApp app) : IClassFixture<TestApp>
{
    private sealed record World(SalesWorld Sales, long Sum, long Count, long Average, long Price, long Goal, long Share, long Date, long Region, long Customer, long Amount, long TargetMonth)
    {
        public DashboardTile Tile(TileKind kind, params long[] measures) => new() { Id = "t1", Kind = kind, Measures = measures };

        /// <summary>The answer for the first tile.</summary>
        public async Task<TileData> AskAsync(DashboardTile tile, string address = "", Person? person = null, params DashboardFilter[] filters)
        {
            var id = await Sales.BoardAsync([tile], filters);
            return await Sales.TilesAsync(x => x.TileAsync(person ?? Sales.Owner, Sales.Workspace, id, null, SalesWorld.Request("t1", address)));
        }

        public async Task<string[]> LinesAsync(DashboardTile tile, string address = "", Person? person = null, params DashboardFilter[] filters) => SalesWorld.Lines((await AskAsync(tile, address, person, filters)).Result!);
    }

    private async Task<World> MakeAsync()
    {
        TestApp.Need();
        var x = await SalesWorld.MakeAsync(app);
        var (sum, goal) = (await x.MeasureAsync("Umsatz", MeasureKind.Sum, "Sales.Betrag"), await x.MeasureAsync("Ziel", MeasureKind.Sum, "Targets.Betrag"));
        return new World(x, sum, await x.MeasureAsync("Verkäufe", MeasureKind.Count, table: "Sales"), await x.MeasureAsync("Schnitt", MeasureKind.Average, "Sales.Betrag"),
            await x.MeasureAsync("Preis", MeasureKind.Formula, table: "Sales", formula: "sum([Betrag]) / sum([Menge])"), goal, await x.MeasureAsync("Erreichung", MeasureKind.Ratio, above: sum, below: goal),
            await x.ColumnAsync("Calendar.Date"), await x.ColumnAsync("Regions.Name"), await x.ColumnAsync("Customers.Kunde"), await x.ColumnAsync("Sales.Betrag"), await x.ColumnAsync("Targets.Monat"));
    }

    private static string Number(object? value) => value is decimal number ? number.ToString("0.####", CultureInfo.InvariantCulture) : value is null ? "-" : Convert.ToString(value, CultureInfo.InvariantCulture)!;

    private static string[] Lines(PivotData pivot) => [.. pivot.Lines.Append(pivot.Total!).Select(x => string.Join("/", x.Keys.Select(Key).DefaultIfEmpty("all")) + "|" + string.Join("|", x.Cells.Append(x.Whole).Select(y => string.Join(",", y.Select(Number)))))];

    private static string Key(object? key) => key is DateOnly day ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : key?.ToString() ?? "-";

    [SkippableFact]
    public async Task A_key_figure_with_its_comparison_and_trend()
    {
        var w = await MakeAsync();
        var tile = w.Tile(TileKind.Number, w.Sum) with { Compare = Compare.PreviousYear, Trend = new(w.Date, TimeGranularity.Month) };
        var period = new DashboardFilter { Id = "f1", Kind = FilterControl.Period, Column = w.Date, Start = ["ThisYear"] };

        // this year until today 11+22+33+44, last year until the same day 10+20+40; the 80 of April are not in it
        var data = await w.AskAsync(tile, filters: period);
        Assert.Equal(["110|70"], SalesWorld.Lines(data.Result!));
        Assert.Equal(["2026-01-01|33", "2026-02-01|-", "2026-03-01|132"], SalesWorld.Lines(data.Trend!)); // the row of tomorrow is there
        Assert.Equal(Compare.PreviousYear, data.Compare);

        // the first quarter, which still runs, against the last three months of 2025, in which nothing was sold
        Assert.Equal(["110|-"], await w.LinesAsync(tile with { Compare = Compare.PreviousPeriod }, "f.f1=2026-01-01..2026-03-31", filters: period));
        // without a period there is nothing to compare with
        data = await w.AskAsync(tile, "all=f1", filters: period);
        Assert.Equal(["415"], SalesWorld.Lines(data.Result!));
        Assert.Equal(Compare.None, data.Compare);
        // a tile with a period of its own does not listen to the one above
        Assert.Equal(["150"], await w.LinesAsync(w.Tile(TileKind.Number, w.Sum) with { Period = new QueryPeriod(w.Date, PeriodKind.LastYear) }, filters: period));
    }

    [SkippableFact]
    public async Task The_largest_stand_alone_and_the_others_together()
    {
        var w = await MakeAsync();
        // Anna 10+40+11+44+100=205, Bert 20+22+55=97, Cara 80+33=113
        var bar = w.Tile(TileKind.Bar, w.Sum) with { Rows = [new(w.Customer)], Top = 1 };
        Assert.Equal(["Anna|205", "*|210"], await w.LinesAsync(bar));
        Assert.Equal(["Anna|205"], await w.LinesAsync(bar with { NoRest = true }));
        Assert.Equal(["Bert|97", "*|318"], await w.LinesAsync(bar with { Sort = new TileSort("m" + w.Sum, false) }));
        Assert.Equal(["Anna|205", "Cara|113", "Bert|97"], await w.LinesAsync(bar with { Top = 3 })); // nothing is left over
        // averages and prices of the others come from their rows: (415-113)/(10-2) and (415-113)/(21-4)
        Assert.Equal(["Cara|56.5", "*|37.75"], await w.LinesAsync(bar with { Measures = [w.Average] }));
        Assert.Equal(["Cara|28.25", "*|17.7647"], await w.LinesAsync(bar with { Measures = [w.Price] }));
        // with colours each one keeps its place
        Assert.Equal(["Anna|Nord|205", "*|Nord|113", "*|Süd|97"], await w.LinesAsync(bar with { Split = [new(w.Region)] }));
        // over a time axis the colours follow the ranking
        Assert.Equal(["2024-01-01|Nord|100", "2024-01-01|Süd|-", "2025-01-01|Nord|130", "2025-01-01|Süd|20", "2026-01-01|Nord|88", "2026-01-01|Süd|77"],
            await w.LinesAsync(w.Tile(TileKind.Line, w.Sum) with { Rows = [new(w.Date, TimeGranularity.Year)], Split = [new(w.Region)] }));
        // the same in the query itself, with a total over everything
        var result = await w.Sales.AskAsync(new DataQuery { Measures = [w.Average], Dimensions = [new(w.Customer)], Tops = [new QueryTop(0, 1, true)], Total = true });
        Assert.Equal(["Cara|56.5", "*|37.75"], SalesWorld.Lines(result));
        Assert.Equal("41.5", Number(result.Total!.Values[0]));
        await Assert.ThrowsAsync<RuleException>(() => w.Sales.AskAsync(new DataQuery { Measures = [w.Sum], Dimensions = [new(w.Date, TimeGranularity.Year)], Tops = [new QueryTop(0, 1, true)] }));
    }

    [SkippableFact]
    public async Task Subtotals_of_a_pivot_come_from_the_rows()
    {
        var w = await MakeAsync();
        var pivot = w.Tile(TileKind.Pivot, w.Sum, w.Average, w.Price) with { Rows = [new(w.Region), new(w.Customer)], Split = [new(w.Date, TimeGranularity.Year)], Sort = new TileSort("m" + w.Sum, true) };
        Assert.Equal([
            "Nord|100,100,100|130,43.3333,21.6667|88,29.3333,14.6667|318,45.4286,24.4615", // 318/7 rows, 318/13 pieces: no sum and no average of the lines below
            "Nord/Anna|100,100,100|50,25,10|55,27.5,18.3333|205,41,22.7778",
            "Nord/Cara|-,-,-|80,80,80|33,33,11|113,56.5,28.25",
            "Süd|-,-,-|20,20,10|77,38.5,12.8333|97,32.3333,12.125",
            "Süd/Bert|-,-,-|20,20,10|77,38.5,12.8333|97,32.3333,12.125",
            "all|100,100,100|150,37.5,18.75|165,33,13.75|415,41.5,19.7619",
        ], Lines((await w.AskAsync(pivot)).Pivot!));

        // shares are never added up: 415 of 650 and not the sum of two shares
        var share = (await w.AskAsync(w.Tile(TileKind.Pivot, w.Share) with { Rows = [new(w.Region)] })).Pivot!;
        Assert.Equal(["Nord|2.12", "Süd|0.194", "all|0.6385"], Lines(share));
        var months = (await w.AskAsync(pivot with { Measures = [w.Count], Rows = [new(w.Date, TimeGranularity.Month), new(w.Customer)], Split = [], Period = new QueryPeriod(w.Date, PeriodKind.ThisQuarter), Sort = null })).Pivot!;
        Assert.Equal(["2026-01-01|2", "2026-01-01/Anna|1", "2026-01-01/Bert|1", "2026-02-01|-", "2026-03-01|3", "2026-03-01/Anna|1", "2026-03-01/Bert|1", "2026-03-01/Cara|1", "all|5"], Lines(months));
    }

    [SkippableFact]
    public async Task A_table_is_sorted_paged_and_totalled()
    {
        var w = await MakeAsync();
        var table = w.Tile(TileKind.Table, w.Sum, w.Average) with { Rows = [new(w.Customer)], Compare = Compare.PreviousYear };
        var data = await w.AskAsync(table, "s=-m" + w.Average);
        Assert.Equal(["Cara|113|56.5", "Anna|205|41", "Bert|97|32.3333"], SalesWorld.Lines(data.Result!));
        Assert.Equal("415|41.5", SalesWorld.Line(data.Result!.Total!));
        Assert.Equal(["Anna|205|41", "Bert|97|32.3333", "Cara|113|56.5"], await w.LinesAsync(table, "s=c" + w.Customer));
        Assert.Empty(await w.LinesAsync(table, "n=2"));
        Assert.Null((await w.AskAsync(table with { NoTotals = true })).Result!.Total);
        foreach (var bad in new[] { "s=m999", "s=c" + w.Region, "s=;drop", "s=-x" + w.Sum })
        {
            Assert.Equal("Dashboard.Filter", (await Assert.ThrowsAsync<RuleException>(() => w.AskAsync(table, bad))).Key);
        }

        // with a period the comparison stands beside, also in the total
        data = await w.AskAsync(table with { Measures = [w.Sum], Period = new QueryPeriod(w.Date, PeriodKind.Between, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31)) }, "s=-m" + w.Sum);
        Assert.Equal(["Bert|22|20", "Anna|11|10"], SalesWorld.Lines(data.Result!));
        Assert.Equal("33|30", SalesWorld.Line(data.Result!.Total!));
    }

    [SkippableFact]
    public async Task Filters_clicks_and_the_way_down_narrow_the_rows()
    {
        var w = await MakeAsync();
        DashboardFilter[] filters = [new() { Id = "f1", Kind = FilterControl.Period, Column = w.Date }, new() { Id = "f2", Kind = FilterControl.List, Column = w.Region, Label = "Gebiet" }, new() { Id = "f3", Kind = FilterControl.Range, Column = w.Amount }];
        var id = await w.Sales.BoardAsync([
            w.Tile(TileKind.Bar, w.Sum) with { Rows = [new(w.Date, TimeGranularity.Year)] }, new() { Id = "t2", Kind = TileKind.Ring, Measures = [w.Sum], Rows = [new(w.Region)], Drill = [new(w.Customer)], X = 6 },
            new() { Id = "t3", Kind = TileKind.Number, Measures = [w.Goal], Y = 9 }, new() { Id = "t4", Kind = TileKind.Number, Measures = [w.Sum], Compare = Compare.PreviousYear, X = 3, Y = 9 }], filters);
        async Task<TileData> Ask(string tile, string address = "") => await w.Sales.TilesAsync(x => x.TileAsync(w.Sales.Owner, w.Sales.Workspace, id, null, SalesWorld.Request(tile, address)));
        async Task<string> Text(string tile, string address = "") => string.Join(" ", SalesWorld.Lines((await Ask(tile, address)).Result!));

        Assert.Equal("Nord|318 Süd|97", await Text("t2"));
        Assert.Equal("Süd|97", await Text("t2", "f.f2=S%C3%BCd"));
        Assert.Equal("Nord|318 Süd|97", await Text("t2", "f.f2=S%C3%BCd&f.f2=Nord"));
        Assert.Equal("Nord|297 Süd|77", await Text("t2", "f.f3=22..100")); // from 22 to 100, both ends included
        Assert.Equal("Nord|88 Süd|77", await Text("t2", "f.f1=2026-01-01.."));

        // a click on 2025 narrows the others, not the tile itself; the key figure compares it with the year before
        Assert.Equal("Nord|130 Süd|20", await Text("t2", "x=t1:0:2025-01-01"));
        Assert.Equal("2024-01-01|100 2025-01-01|150 2026-01-01|165", await Text("t1", "x=t1:0:2025-01-01"));
        Assert.Equal("150|100", await Text("t4", "x=t1:0:2025-01-01"));
        Assert.Equal("2025-01-01|20 2026-01-01|77", await Text("t1", "x=t2:0:S%C3%BCd"));
        // two clicks count together; a year outside of the period leaves nothing over
        Assert.Equal("20|-", await Text("t4", "x=t1:0:2025-01-01&x=t2:0:S%C3%BCd"));
        Assert.Equal("", await Text("t2", "f.f1=2026-01-01..2026-12-31&x=t1:0:2025-01-01"));

        // down the date: year, quarter, month, day
        var deeper = await Ask("t1", "d=t1:2025-01-01");
        Assert.Equal(["2025-01-01|70", "2025-04-01|80", "2025-07-01|-", "2025-10-01|-"], SalesWorld.Lines(deeper.Result!));
        Assert.True(deeper.GoesDeeper);
        Assert.Equal("2025-01-01|30 2025-02-01|40 2025-03-01|-", await Text("t1", "d=t1:2025-01-01&d=t1:2025-01-01"));
        var days = await Ask("t1", "d=t1:2025-01-01&d=t1:2025-01-01&d=t1:2025-01-01");
        Assert.Equal((31, false, 3), (days.Result!.Rows.Count, days.GoesDeeper, days.Path.Count));
        // down a chosen order, and a click there carries the way that led to it
        Assert.Equal("Anna|205 Cara|113", await Text("t2", "d=t2:Nord"));
        Assert.Equal("2024-01-01|100 2025-01-01|50 2026-01-01|55", await Text("t1", "d=t2:Nord&x=t2:1:Anna"));
        Assert.Equal("", await Text("t1", "d=t2:S%C3%BCd&x=t2:1:Anna")); // Anna is not in Süd

        // the goals hang on regions, not on customers or amounts: the tile says which filter does not reach it
        var goal = await Ask("t3", "f.f2=Nord&f.f3=1..5&d=t2:Nord&x=t2:1:Anna");
        Assert.Equal(["Betrag", "Kunde"], goal.Unreached);
        Assert.Equal(["150"], SalesWorld.Lines(goal.Result!));
    }

    [SkippableFact]
    public async Task What_the_dashboard_does_not_offer_is_refused()
    {
        var w = await MakeAsync();
        var reader = await w.Sales.ReaderAsync("Reader");
        var filter = new DashboardFilter { Id = "f1", Kind = FilterControl.List, Column = w.Region };
        var id = await w.Sales.BoardAsync([w.Tile(TileKind.Bar, w.Sum) with { Rows = [new(w.Region)] }, new() { Id = "t2", Kind = TileKind.Number, Measures = [w.Sum], X = 6 }], filter);
        Task<TileData> Ask(string tile, string address) => w.Sales.TilesAsync(x => x.TileAsync(reader, w.Sales.Workspace, id, null, SalesWorld.Request(tile, address)));

        await Ask("t2", "utm=1&f.f1=Nord"); // other fields of the address are none of its business
        await Assert.ThrowsAsync<NotFoundException>(() => Ask("t9", ""));
        foreach (var bad in new[]
        {
            "f.f9=Nord", $"f.{w.Amount}=1", "all=f9", "x=t9:0:Nord", "x=t1:1:Nord", "x=t1:Nord", "x=t2:0:Nord", "x=t1:-1:Nord", "d=t1:Nord", "d=t2:Nord", "d=t9:Nord", "d=Nord",
        })
        {
            Assert.Equal("Dashboard.Filter", (await Assert.ThrowsAsync<RuleException>(() => Ask("t2", bad))).Key);
        }

        Task<RowsBehind> Rows(string tile, string point, int measure = 0) => w.Sales.TilesAsync(x => x.RowsAsync(reader, w.Sales.Workspace, id, null, SalesWorld.Request(tile), [point], measure, 1));
        foreach (var bad in (Func<Task>[])[() => Rows("t1", "1:Nord"), () => Rows("t1", "x"), () => Rows("t1", "0:Nord", 1), () => Rows("t2", "0:Nord")])
        {
            Assert.Equal("Dashboard.Filter", (await Assert.ThrowsAsync<RuleException>(bad)).Key);
        }

        await Assert.ThrowsAsync<NotFoundException>(() => w.Sales.TilesAsync(x => x.ValuesAsync(reader, w.Sales.Workspace, id, null, "f9", null, 1)));
        await Assert.ThrowsAsync<ForbiddenException>(() => w.Sales.TilesAsync(x => x.PreviewAsync(reader, w.Sales.Workspace, id, new DashboardDocument(), SalesWorld.Request("t1"))));
        await Assert.ThrowsAsync<NotFoundException>(() => w.Sales.TilesAsync(x => x.TileAsync(reader, w.Sales.Workspace, id, "draft", SalesWorld.Request("t1"))));
    }

    [SkippableFact]
    public async Task Region_North_holds_in_every_kind_of_tile()
    {
        var w = await MakeAsync();
        var north = await w.Sales.ReaderAsync("North");
        await app.WithAsync(sp => sp.GetRequiredService<RowRuleService>().SaveAsync(w.Sales.Owner, w.Sales.Workspace, 0, new RowRuleForm(w.Region, "p" + north.Id, ["Nord"], 0)));
        var (year, region, customer) = (new QueryDimension(w.Date, TimeGranularity.Year), new QueryDimension(w.Region), new QueryDimension(w.Customer));
        DashboardTile Tile(string id, TileKind kind, params long[] measures) => new() { Id = id, Kind = kind, Measures = measures };
        DashboardTile[] tiles =
        [
            Tile("t1", TileKind.Number, w.Sum) with { Trend = year, Period = new QueryPeriod(w.Date, PeriodKind.ThisYear), Compare = Compare.PreviousYear }, Tile("t2", TileKind.Bar, w.Sum) with { Rows = [customer], Top = 1 },
            Tile("t3", TileKind.Line, w.Sum) with { Rows = [year], Split = [region] }, Tile("t4", TileKind.Combo, w.Sum) with { Rows = [year], Lines = [w.Average] }, Tile("t5", TileKind.Ring, w.Sum) with { Rows = [region], Drill = [customer] },
            Tile("t6", TileKind.Table, w.Sum) with { Rows = [region] }, Tile("t7", TileKind.Pivot, w.Sum) with { Rows = [region, customer], Split = [year] }, Tile("t8", TileKind.Heat, w.Sum) with { Rows = [customer], Split = [year] },
            Tile("t9", TileKind.Scatter, w.Sum, w.Count) with { Rows = [customer] }, Tile("t10", TileKind.Gauge, w.Sum) with { TargetMeasure = w.Goal },
        ];
        var id = await w.Sales.BoardAsync(tiles, new DashboardFilter { Id = "f1", Kind = FilterControl.List, Column = w.Region });
        async Task<string> Ask(string tile, string address = "", Person? person = null)
        {
            var data = await w.Sales.TilesAsync(x => x.TileAsync(person ?? north, w.Sales.Workspace, id, null, SalesWorld.Request(tile, address)));
            return string.Join(" ", (data.Pivot is { } pivot ? Lines(pivot) : SalesWorld.Lines(data.Result!)).Concat(data.Trend is { } trend ? SalesWorld.Lines(trend) : []).Concat(data.Result?.Total is { } total ? ["=" + SalesWorld.Line(total)] : [])
                .Concat(data.Target is { } target ? [">" + Number(target)] : []));
        }

        Assert.Equal("88|50 2026-01-01|88", await Ask("t1"));
        Assert.Equal("Anna|205 *|113", await Ask("t2"));
        Assert.Equal("2024-01-01|Nord|100 2025-01-01|Nord|130 2026-01-01|Nord|88", await Ask("t3"));
        Assert.Equal("2024-01-01|100|100 2025-01-01|130|43.3333 2026-01-01|88|29.3333", await Ask("t4"));
        Assert.Equal("Nord|318 =318", await Ask("t5"));
        Assert.Equal("Nord|318 =318", await Ask("t6"));
        Assert.Equal("Nord|100|130|88|318 Nord/Anna|100|50|55|205 Nord/Cara|-|80|33|113 all|100|130|88|318", await Ask("t7"));
        Assert.Equal("Anna|2024-01-01|100 Anna|2025-01-01|50 Anna|2026-01-01|55 Cara|2024-01-01|- Cara|2025-01-01|80 Cara|2026-01-01|33", await Ask("t8"));
        Assert.Equal("Anna|205|5 Cara|113|2", await Ask("t9"));
        Assert.Equal("318 >150", await Ask("t10"));
        Assert.Equal("415 >650", await Ask("t10", person: w.Sales.Owner));

        // asking for the other region gives nothing, whichever way
        foreach (var way in (string[])["f.f1=S%C3%BCd", "x=t5:0:S%C3%BCd", "d=t5:S%C3%BCd"])
        {
            Assert.Equal("=-", await Ask("t5", way.StartsWith('x') ? "f.f1=S%C3%BCd" : way));
            Assert.DoesNotContain("97", await Ask("t2", way));
        }

        Assert.Equal(["Nord"], (await w.Sales.TilesAsync(x => x.ValuesAsync(north, w.Sales.Workspace, id, null, "f1", null, 1))).Values);
        Assert.Empty((await w.Sales.TilesAsync(x => x.ValuesAsync(north, w.Sales.Workspace, id, null, "f1", "SÜ", 1))).Values);
        Assert.Equal(["Süd"], (await w.Sales.TilesAsync(x => x.ValuesAsync(w.Sales.Owner, w.Sales.Workspace, id, null, "f1", "SÜ", 1))).Values);
        Task<RowsBehind> Rows(Person person, params string[] points) => w.Sales.TilesAsync(x => x.RowsAsync(person, w.Sales.Workspace, id, null, SalesWorld.Request("t6"), points, 0, 1));
        Assert.Equal((7, 0, 3), ((await Rows(north)).Total, (await Rows(north, "0:Süd")).Total, (await Rows(w.Sales.Owner, "0:Süd")).Total));
    }

    [SkippableFact]
    public async Task The_rows_behind_a_value_without_hidden_columns()
    {
        var w = await MakeAsync();
        var reader = await w.Sales.ReaderAsync("Reader");
        var id = await w.Sales.BoardAsync([w.Tile(TileKind.Bar, w.Sum) with { Rows = [new(w.Date, TimeGranularity.Year)], Split = [new(w.Region)] }], new DashboardFilter { Id = "f1", Kind = FilterControl.Period, Column = w.Date });
        Task<RowsBehind> Rows(string address, params string[] points) => w.Sales.TilesAsync(x => x.RowsAsync(reader, w.Sales.Workspace, id, null, SalesWorld.Request("t1", address), points, 0, 1));
        var rows = await Rows("", "0:2025-01-01", "4:Nord"); // the split stands behind the four steps of the date
        Assert.Equal(("Sales", 3L, "Datum KundeNr Betrag Menge Date Name"), (rows.Table, rows.Total, string.Join(" ", rows.Columns.Select(x => x.Name))));
        Assert.Equal(["80", "40", "10"], rows.Rows.Select(x => Number(x[2]))); // the newest first; together the 130 of the bar
        Assert.Equal(2, (await Rows("f.f1=2025-02-01..", "0:2025-01-01", "4:Nord")).Total);
        Assert.Equal(1, (await Rows("d=t1:2025-01-01&d=t1:2025-04-01", "4:Nord")).Total);

        var table = await w.Sales.TableAsync("Sales");
        var amount = (await app.WithAsync(sp => sp.GetRequiredService<Infrastructure.Tables.TableService>().ColumnsAsync(w.Sales.Owner, w.Sales.Workspace, table))).Single(x => x.Name == "Betrag");
        await app.WithAsync(sp => sp.GetRequiredService<Infrastructure.Tables.TableService>().SaveColumnAsync(w.Sales.Owner, w.Sales.Workspace, table, amount.Id, new Infrastructure.Tables.ColumnForm("Betrag", amount.Type, amount.Notation, amount.Version, true)));
        Assert.Equal("Datum KundeNr Menge Date Name", string.Join(" ", (await Rows("", "0:2025-01-01")).Columns.Select(x => x.Name)));
    }

    [SkippableFact]
    public async Task One_person_has_only_a_few_queries_at_once()
    {
        TestApp.Need();
        var gate = new QueryGate();
        var inside = new List<IDisposable>();
        for (var i = 0; i < QueryGate.AtOnce; i++)
        {
            inside.Add(await gate.EnterAsync(1, default));
        }

        using var gone = new CancellationTokenSource();
        var (waiting, left) = (gate.EnterAsync(1, default), gate.EnterAsync(1, gone.Token));
        Assert.False(waiting.IsCompleted);
        (await gate.EnterAsync(2, default)).Dispose(); // somebody else does not wait
        await gone.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => left);
        inside[0].Dispose();
        inside[0].Dispose(); // leaving twice counts once
        await waiting;
        Assert.False(gate.EnterAsync(1, default).IsCompleted);
    }
}
