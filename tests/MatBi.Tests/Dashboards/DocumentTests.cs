using MatBi.Core;
using MatBi.Core.Dashboards;
using MatBi.Core.Enums;
using MatBi.Core.Model;

namespace MatBi.Tests.Dashboards;

/// <summary>What a document has to look like, whoever sends it.</summary>
public sealed class DocumentTests
{
    private static DashboardTile Tile(string id, int x, int y, int w = 6, int h = 4, TileKind kind = TileKind.Bar) => new() { Id = id, Kind = kind, X = x, Y = y, W = w, H = h };

    private static DashboardDocument Of(params DashboardTile[] tiles) => new() { Pages = [new DashboardPage { Id = "p1", Tiles = tiles }] };

    private static DashboardTile One(DashboardTile tile) => DashboardRules.Normalise(Of(tile)).Tiles.Single();

    private static string Places(DashboardDocument document) => string.Join(" ", document.Pages[0].Tiles.Select(x => $"{x.Id}:{x.X},{x.Y},{x.W},{x.H}"));

    [Fact]
    public void An_empty_document_gets_a_page()
    {
        var page = Assert.Single(DashboardRules.Read("{}").Pages);
        Assert.Equal(("p1", ""), (page.Id, page.Name));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("[]")]
    [InlineData("""{"pages":[null]}""")]
    [InlineData("""{"pages":[{"id":"P 1"}]}""")]
    [InlineData("""{"pages":[{"id":"p1"},{"id":"p1"}]}""")]
    [InlineData("""{"pages":[{"id":"p1","tiles":[{"id":"t1","kind":"Bar"}]},{"id":"p2","tiles":[{"id":"t1","kind":"Bar"}]}]}""")]
    [InlineData("""{"pages":[{"id":"p1","tiles":[{"id":"t1","kind":"Script"}]}]}""")]
    [InlineData("""{"pages":[{"id":"p1","tiles":[{"id":"t1","kind":2}]}]}""")]
    [InlineData("""{"pages":[{"id":"p1","tiles":[{"id":"t1"}]}]}""")]
    [InlineData("""{"filters":[{"id":"f1","kind":"Period","column":1,"start":["drop table"]}]}""")]
    [InlineData("""{"filters":[{"id":"f1","kind":"Range","column":1,"start":["1..x"]}]}""")]
    public void What_is_no_dashboard_is_refused(string? json) => Assert.Contains(Assert.Throws<RuleException>(() => DashboardRules.Read(json)).Key, (string[])["Dashboard.Broken", "Dashboard.Filter"]);

    [Fact]
    public void Too_much_is_refused()
    {
        Assert.Equal("Dashboard.TooMuch", Assert.Throws<RuleException>(() => DashboardRules.Normalise(Of([.. Enumerable.Range(1, 41).Select(x => Tile("t" + x, 0, x))]))).Key);
        Assert.Equal("Dashboard.TooHigh", Assert.Throws<RuleException>(() => DashboardRules.Normalise(Of([.. Enumerable.Range(1, 20).Select(x => Tile("t" + x, 0, x, 12, 24))]))).Key);
        Assert.Equal("Rule.TooLong", Assert.Throws<RuleException>(() => DashboardRules.Normalise(Of(Tile("t1", 0, 0) with { Title = new string('x', 101) }))).Key);
    }

    [Fact]
    public void Tiles_stay_in_the_grid_and_never_lie_on_each_other()
    {
        Assert.Equal("t1:0,0,12,4", Places(DashboardRules.Normalise(Of(Tile("t1", 7, 5, 99)))));
        Assert.Equal("t1:9,0,3,4", Places(DashboardRules.Normalise(Of(Tile("t1", 11, 0, 1, 1)))));
        Assert.Equal("t1:0,0,6,4 t2:6,0,6,4 t3:3,4,6,4", Places(DashboardRules.Normalise(Of(Tile("t1", 0, 0), Tile("t3", 3, 1), Tile("t2", 6, 0)))));
        Assert.Equal("t1:0,0,6,4 t2:0,4,6,4", Places(DashboardRules.Normalise(Of(Tile("t1", 0, 0), Tile("t2", 0, 30))))); // no holes above a tile
        var huge = DashboardRules.Normalise(Of(Tile("t1", -5, -5, 6, 900)));
        Assert.Equal("t1:0,0,6,24", Places(huge));
        Assert.Equal(Places(huge), Places(DashboardRules.Normalise(huge)));
    }

    [Fact]
    public void A_tile_keeps_only_what_its_kind_uses()
    {
        var full = Tile("t1", 0, 0) with
        {
            Measures = [1, 1, 2, -3, 0, 3], Rows = [new(5, TimeGranularity.Year), new(6)], Split = [new(7)], Lines = [9], Text = "x", Image = 4, Target = 5, Top = 900, Area = true, Lying = true, Stacked = true, NoTotals = true,
            Sort = new TileSort("m2", true), Wanted = Wanted.More, Trend = new(5, TimeGranularity.Month),
        };
        var bar = One(full);
        Assert.Equal([1], bar.Measures); // with colours there is one measure
        Assert.Equal([new QueryDimension(5, TimeGranularity.Year)], bar.Rows);
        Assert.Equal((50, true, true, false, false), (bar.Top, bar.Lying, bar.Stacked, bar.Area, bar.NoTotals));
        Assert.Equal(((string?)null, (long?)null, (decimal?)null, (TileSort?)null, (QueryDimension?)null), (bar.Text, bar.Image, bar.Target, bar.Sort, bar.Trend));
        Assert.Equal([1, 2, 3], One(full with { Split = [] }).Measures);
        Assert.Equal(new TileSort("m2", true), One(full with { Split = [] }).Sort);

        var text = One(full with { Kind = TileKind.Text });
        Assert.Equal(("x", 0, 0), (text.Text, text.Measures.Count, text.Rows.Count));
        var number = One(full with { Kind = TileKind.Number, Compare = Compare.PreviousYear });
        Assert.Equal((1, 0, Compare.PreviousYear, Wanted.More, new QueryDimension(5, TimeGranularity.Month)), (number.Measures.Count, number.Rows.Count, number.Compare, number.Wanted, number.Trend));
        var combo = One(full with { Kind = TileKind.Combo, Lines = [2, 9] });
        Assert.Equal([1, 2, 3], combo.Measures);
        Assert.Equal([9], combo.Lines);
        Assert.Equal(2, One(full with { Filters = [new(4, FilterKind.In, ["a"]), new(4, FilterKind.In, []), new(4, FilterKind.Empty, [])] }).Filters.Count);
    }

    [Fact]
    public void The_order_on_a_phone_names_every_tile_once()
    {
        DashboardDocument Phone(params string[] ids) => DashboardRules.Normalise(new DashboardDocument { Pages = [new DashboardPage { Id = "p1", Tiles = [Tile("t1", 0, 0), Tile("t2", 6, 0), Tile("t3", 0, 4)], Phone = ids }] });
        Assert.Empty(Phone().Pages[0].Phone);
        Assert.Empty(Phone("t1", "t2", "t3").Pages[0].Phone);
        Assert.Equal(["t3", "t1", "t2"], Phone("t3", "gone", "t3").Pages[0].Phone);
    }

    [Fact]
    public void Going_deeper_follows_the_date_or_the_chosen_order()
    {
        string Levels(DashboardTile tile) => string.Join(" ", One(tile).Levels().Select(x => $"{x.Column}{(x.Grain == TimeGranularity.None ? "" : x.Grain)}"));
        var bar = Tile("t1", 0, 0) with { Measures = [1], Rows = [new(5, TimeGranularity.Year)] };
        Assert.Equal("5Year 5Quarter 5Month 5Day", Levels(bar));
        Assert.Equal("5Quarter 5Month 5Day", Levels(bar with { Rows = [new(5, TimeGranularity.Quarter)] }));
        Assert.Equal("5Year 6 7", Levels(bar with { Drill = [new(6), new(7)] }));
        Assert.Equal("6", Levels(bar with { Rows = [new(6)] }));
        Assert.Equal("5Year", Levels(bar with { Kind = TileKind.Table }));
        Assert.Equal([new(6), new(7), new(8)], One(bar with { Rows = [new(6)], Drill = [new(7)], Split = [new(8)] }).Offers());
    }

    [Fact]
    public void Filter_values_have_a_fixed_form()
    {
        Assert.Equal((PeriodKind.Last90Days, null, null), FilterValues.Period("Last90Days"));
        Assert.Equal((PeriodKind.Between, new DateOnly(2026, 1, 1), null), FilterValues.Period("2026-01-01.."));
        Assert.Equal((-1.5m, 20m), FilterValues.Range("-1.5..20"));
        Assert.Equal(["2026-01-01..2026-02-01"], FilterValues.Read(FilterControl.Period, ["2026-01-01..2026-02-01"]));
        Assert.Empty(FilterValues.Read(FilterControl.Period, ["", ".."]));
        Assert.Equal(["", "Nord"], FilterValues.Read(FilterControl.List, ["", "Nord", "Nord"]));
        foreach (var bad in (string[])["10", "Between", "last7days", "2026-13-01..", "x"])
        {
            Assert.Throws<RuleException>(() => FilterValues.Period(bad));
        }

        foreach (var bad in (string[])["10", "1,5..", "1e5..", "a..b"])
        {
            Assert.Throws<RuleException>(() => FilterValues.Range(bad));
        }
    }
}
