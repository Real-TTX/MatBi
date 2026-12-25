using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Ai;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;

namespace MatBi.Infrastructure.Ai;

/// <param name="Name">What the AI would call it, or null.</param>
/// <param name="New">Measures the document needs and nobody has made yet. They have a <see cref="DraftService"/> number in the document until a person confirms them.</param>
public sealed record AiDashboard(DashboardDocument Document, string? Name, IReadOnlyList<NewMeasure> New);

/// <summary>The first draft of a dashboard. The AI chooses what is shown; where it stands is decided here, and the document goes through the same rules as one from the editor.</summary>
public sealed partial class ModelAi
{
    private const int MostDrafted = 12;
    private const int MostDraftFilters = 4;
    private static readonly TileKind[] Drafted = [TileKind.Number, TileKind.Bar, TileKind.Line, TileKind.Combo, TileKind.Ring, TileKind.Table, TileKind.Pivot, TileKind.Heat, TileKind.Scatter];

    /// <summary>Drafts a dashboard for a table or a wish. Nothing is stored, also not the sums and counts it needs and nobody has made yet.</summary>
    /// <param name="table">Null for every table.</param>
    /// <exception cref="RuleException">Why there is none, as a sentence for the person.</exception>
    public async Task<AiDashboard> DashboardAsync(Person person, long workspace, long? table, string? wish, CancellationToken cancel = default)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        var text = table is null || !string.IsNullOrWhiteSpace(wish) ? Wish(wish, "Wish") : null;
        var (catalog, shown) = await CatalogAsync(person, workspace, true, cancel);
        var about = table is null ? null : catalog.Tables.FirstOrDefault(x => x.Id == table) ?? throw new NotFoundException();
        (string Answer, string Mistake)? before = null;
        while (true)
        {
            var answer = (await AskAsync(person, workspace, AiAction.Dashboard, "dashboard", "Wish", $$$"""
                You draft a dashboard for the program MatBi, which calculates the numbers itself. {{{Data}}}
                Use only the measures and columns of "catalog", by their "id". Never invent one. "about" is the table it is about, when there is one; "wish" says what the person wants.
                Answer with exactly one JSON object of this shape:
                {"dashboard":{"name":"short name","new":[{"id":"n1","kind":"Sum","of":"c3","name":"Revenue"}],"tiles":[{"kind":"Bar","title":null,"measures":["m1"],"lines":[],"rows":[{"column":"c2","step":"Month"}],"split":null,"compare":"None","trend":null,"top":null,"stacked":false}],"period":{"kind":"ThisYear","from":null,"to":null},"filters":["c2","c5"]}}
                new: only numbers that "measures" of the catalog lack; "kind" is one of {{{string.Join(", ", Proposed)}}}, "of" the "id" of a column or, for Count, of a table; Sum and Average only for amounts and quantities. Tiles use them by their own "id".
                tiles: 5 to 9, the most important first. "kind" is one of {{{string.Join(", ", Drafted)}}}: first 3 or 4 Number, then a Line or Combo along a date, then what splits it up, at the end a Table.
                measures: Number, Ring and Heat take 1, Scatter 2 or 3, the others up to 4. lines: only for Combo, drawn as lines. rows: what the numbers are grouped by, 1 for charts, up to 3 for Table and Pivot, none for Number; "step" only for dates: {{{Names<TimeGranularity>(x => x != TimeGranularity.None)}}}.
                split: null, or a second column for the colours, or for the columns of Pivot and Heat, which needs it; then only 1 measure. compare: PreviousYear or PreviousPeriod for Number, else None. trend: for Number null or the "id" of a column with dates. top: null, or a number up to {{{DashboardRules.MostSlices}}} when there are many values.
                filters: up to {{{MostDraftFilters}}} columns people choose from above the tiles, first a date, prefer the one of the table of the kind Calendar.
                period: null, or the time the wish asks for, one of {{{Names<PeriodKind>()}}}; "from" and "to" only with Between. The date of "filters" starts with it, so leave the time out of name and title.
                title and name: null or short, in the language of the wish, else of the names of the catalog. "before" is an earlier answer of yours with the mistake in it. When the catalog has nothing for it, answer {"dashboard":null}.
                """, new { today = queries.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), catalog = shown, about = about is null ? null : "t" + Id(about.Id), wish = text, before = before is { } old ? new { answer = old.Answer, mistake = old.Mistake } : null }, cancel)).GetProperty("dashboard");
            if (answer.ValueKind != JsonValueKind.Object)
            {
                throw new RuleException("Ai.Dashboard.Unclear", "Wish");
            }

            try
            {
                return await BuildAsync(person, workspace, catalog, answer, before is not null, cancel);
            }
            catch (RuleException ex) when (before is null)
            {
                before = (answer.GetRawText(), TextCatalog.Get("en", ex.Key, [.. ex.Values]));
            }
            catch (RuleException)
            {
                throw new RuleException("Ai.Dashboard.Refused", "Wish");
            }
        }
    }

    /// <param name="last">Then a tile that does not work is left out as long as others do.</param>
    private async Task<AiDashboard> BuildAsync(Person person, long workspace, Model.Catalog catalog, JsonElement answer, bool last, CancellationToken cancel)
    {
        var columns = catalog.Tables.SelectMany(x => x.Columns).ToDictionary(x => x.Id);
        var (made, fresh) = await FreshAsync(person, workspace, catalog, answer, cancel);
        var (tiles, wrong) = (new List<DashboardTile>(), (RuleException?)null);
        foreach (var one in List(answer, "tiles").Take(MostDrafted))
        {
            try
            {
                var tile = DashboardRules.Normalise(Tile(one) with { Id = "t" + Id(tiles.Count + 1) });
                await queries.CheckAsync(person, workspace, new DataQuery { Measures = [.. tile.Measures, .. tile.Lines], Dimensions = [.. tile.Rows, .. tile.Split, .. tile.Trend is { } trend ? [trend] : Array.Empty<QueryDimension>()] }, [.. fresh.Select(x => x.Row(workspace))], cancel);
                tiles.Add(tile);
            }
            catch (RuleException ex)
            {
                wrong ??= ex;
            }
        }

        if (tiles.Count == 0 || wrong is not null && !last)
        {
            throw wrong ?? new RuleException("Dashboard.NoTiles");
        }

        var filters = List(answer, "filters").Select(x => x.ValueKind == JsonValueKind.String ? Column(x.GetString()) : throw Refused()).DistinctBy(x => x.Id).Take(MostDraftFilters)
            .Select((x, i) => new DashboardFilter { Id = "f" + Id(i + 1), Column = x.Id, Kind = IsDate(x) ? FilterControl.Period : x.Type is ColumnType.Whole or ColumnType.Decimal ? FilterControl.Range : FilterControl.List }).ToList();
        if (answer.TryGetProperty("period", out var asked) && asked.ValueKind == JsonValueKind.Object)
        {
            filters = Starting(filters, Known<PeriodKind>(asked.Text("kind")) is var kind && kind != PeriodKind.Between ? kind.ToString() : FilterValues.Write(Day(asked.Text("from")), Day(asked.Text("to"))));
        }

        var document = DashboardRules.Normalise(new DashboardDocument { Pages = [new DashboardPage { Id = "p1", Tiles = DraftService.Place(tiles) }], Filters = filters });
        return new AiDashboard(document, answer.Text("name")?.Trim() is { Length: > 0 and <= Limits.Name } name ? name : null, [.. fresh.Where(x => document.Measures().Contains(x.Id))]);

        // The time of the wish is where the first date begins. When the answer has none to choose from, the one of the tiles is taken.
        List<DashboardFilter> Starting(List<DashboardFilter> all, string start)
        {
            var date = all.Find(x => x.Kind == FilterControl.Period)
                ?? (tiles.SelectMany(x => x.Rows.Concat(x.Split).Concat(x.Trend is { } trend ? [trend] : [])).FirstOrDefault(x => x.Grain != TimeGranularity.None) is { } used ? new DashboardFilter { Id = "f" + Id(all.Count + 1), Column = used.Column, Kind = FilterControl.Period } : throw Refused());
            return [date with { Start = [start] }, .. all.Where(x => x != date)];
        }

        DashboardTile Tile(JsonElement one)
        {
            var kind = Known<TileKind>(one.Text("kind"));
            var shape = Drafted.Contains(kind) ? DashboardRules.Shape(kind) : throw Refused();
            var (measures, rows) = (Measures(one, "measures"), List(one, "rows").Select(Dimension).ToList());
            var split = one.TryGetProperty("split", out var second) && second.ValueKind == JsonValueKind.Object ? Dimension(second) : null;
            if (measures.Count < shape.LeastMeasures || rows.Count < shape.LeastRows || shape.LeastSplit > 0 && split is null)
            {
                throw new RuleException(kind == TileKind.Heat ? "Tile.NeedsTwoDimensions" : measures.Count < shape.LeastMeasures ? kind == TileKind.Scatter ? "Tile.NeedsTwoMeasures" : "Tile.NeedsMeasure" : "Tile.NeedsDimension");
            }

            return new DashboardTile
            {
                Kind = kind, Title = one.Text("title")?.Trim() is { Length: > 0 and <= DashboardRules.LongestName } title ? title : null, Measures = measures, Lines = Measures(one, "lines"), Rows = rows, Split = split is null ? [] : [split],
                Compare = kind == TileKind.Number && one.Text("compare") is { } compare ? Known<Compare>(compare) : Compare.None, Trend = kind == TileKind.Number && one.Text("trend") is { } trend && IsDate(Column(trend)) ? new QueryDimension(Column(trend).Id, TimeGranularity.Month) : null,
                Top = Whole(one, "top") is > 0 and <= DashboardRules.MostTop and var top ? top : 0, Stacked = one.Bool("stacked") ?? false, Lying = kind == TileKind.Bar && rows is [{ Grain: TimeGranularity.None }] && split is null,
            };
        }

        QueryDimension Dimension(JsonElement one)
        {
            var column = Column(one.Text("column"));
            return new QueryDimension(column.Id, !IsDate(column) ? TimeGranularity.None : one.Text("step") is { } step ? Known<TimeGranularity>(step) : TimeGranularity.Month);
        }

        List<long> Measures(JsonElement one, string name) => [.. List(one, name).Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()! : throw Refused())
            .Select(x => made.TryGetValue(x, out var known) ? known : Number(x, 'm') is { } number && catalog.Measures.Any(y => y.Id == number) ? number : throw Refused())];
        Model.CatalogColumn Column(string? id) => Number(id, 'c') is { } number && columns.TryGetValue(number, out var column) ? column : throw Refused();
    }

    /// <summary>The sums and counts the answer asks for, by its own names for them. What is there already is taken, the others are only proposed.</summary>
    private async Task<(Dictionary<string, long> Made, List<NewMeasure> New)> FreshAsync(Person person, long workspace, Model.Catalog catalog, JsonElement answer, CancellationToken cancel)
    {
        var (made, fresh) = (new Dictionary<string, long>(), new List<NewMeasure>());
        var model = await models.EditAsync(person, workspace, cancel);
        var used = List(answer, "tiles").SelectMany(x => List(x, "measures").Concat(List(x, "lines"))).Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()).ToHashSet();
        foreach (var one in List(answer, "new").Take(MostProposals).Where(x => used.Contains(x.Text("id"))))
        {
            var kind = Known<MeasureKind>(one.Text("kind"));
            var table = kind == MeasureKind.Count ? catalog.Tables.FirstOrDefault(x => Number(one.Text("of"), 't') == x.Id) : null;
            var column = catalog.Tables.SelectMany(x => x.Columns).FirstOrDefault(x => Number(one.Text("of"), 'c') == x.Id);
            if (!Proposed.Contains(kind) || (table?.Name ?? column?.Name) is not { } name || kind is MeasureKind.Sum or MeasureKind.Average && column?.Type is not (ColumnType.Whole or ColumnType.Decimal))
            {
                throw Refused();
            }

            var wanted = one.Text("name")?.Trim() is { Length: > 0 and <= Limits.Name - 5 } own && own.AsSpan().IndexOfAny('[', ']') < 0 ? own : name;
            var (there, form) = Model.ModelService.Basic(model, kind, table?.Id, column?.Id, [wanted], [.. fresh.Select(x => x.Form.Name!)]);
            var same = fresh.Find(x => form is not null && (x.Form.Kind, x.Form.TableId, x.Form.ColumnId) == (form.Kind, form.TableId, form.ColumnId));
            if (there is null && same is null)
            {
                fresh.Add(same = new NewMeasure(DraftService.FirstNew + fresh.Count, form!));
            }

            made[one.Text("id")!] = there?.Id ?? same!.Id;
        }

        return (made, fresh);
    }
}
