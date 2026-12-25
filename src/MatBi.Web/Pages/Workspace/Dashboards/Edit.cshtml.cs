using System.Globalization;
using System.Text.Json;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Model;
using MatBi.Web.Infrastructure;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Dashboards;

/// <summary>The editor. The page brings the draft and what can be chosen; js/editor changes the document in the browser and sends it back whole, and the service checks it like any other.</summary>
[NeedsDashboard(WorkspaceLevel.Edit)]
public sealed class EditModel(DashboardService dashboards, TileService tiles, ModelService models, ILogger<EditModel> log) : DashboardPageModel
{
    private static readonly TimeGranularity[] Grains = [TimeGranularity.Month, TimeGranularity.Quarter, TimeGranularity.Year, TimeGranularity.Week, TimeGranularity.Day];
    private Catalog _catalog = null!;

    /// <summary>What js/editor starts with, as JSON.</summary>
    public string Start { get; private set; } = "";

    /// <summary>The measures, and below them sums and counts nobody has made yet: <c>Sum:12</c>, <c>Count:t3</c>.</summary>
    public IReadOnlyList<Choice> Measures { get; private set; } = [];

    /// <summary>Every column, a date once for each step: <c>12</c>, <c>13:Month</c>.</summary>
    public IReadOnlyList<Choice> Dimensions { get; private set; } = [];

    public IReadOnlyList<Choice> Dates => [.. Dimensions.Where(x => x.Value.Contains(':', StringComparison.Ordinal))];

    public IReadOnlyList<Choice> Columns { get; private set; } = [];

    public IReadOnlyList<Choice> DateColumns { get; private set; } = [];

    public static IReadOnlyList<Choice> Periods => [new("", T("Edit.Period.Above")), .. BoardTexts.Periods.Select(x => new Choice(x.ToString(), T("Period." + x)))];

    public static IReadOnlyList<Choice> Compares => [.. Enum.GetValues<Compare>().Select(x => new Choice(x.ToString(), T("Compare." + x)))];

    public static IReadOnlyList<Choice> WantedChoices => [.. Enum.GetValues<Wanted>().Select(x => new Choice(x.ToString(), T("Edit.Wanted." + x)))];

    public static IReadOnlyList<Choice> Tops => [new("0", T("Explore.Top.All")), .. new[] { 3, 5, 6, 10, 15, 20, 50 }.Select(x => new Choice(x.ToString(CultureInfo.InvariantCulture), T("Edit.Top.Some", x)))];

    public async Task OnGetAsync()
    {
        var draft = await dashboards.DraftAsync(Person, WorkspaceId, Id, Ct);
        _catalog = await models.CatalogAsync(draft.Reading, Ct);
        var columns = _catalog.Tables.SelectMany(x => x.Columns.Select(y => (Table: x, Column: y))).ToList();
        Columns = [.. columns.Select(x => new Choice(Text(x.Column.Id), x.Column.Name, x.Table.Name))];
        DateColumns = [.. columns.Where(x => IsDate(x.Column)).OrderByDescending(x => x.Table.Kind == TableKind.Calendar).Select(x => new Choice(Text(x.Column.Id), x.Column.Name, x.Table.Name))];
        Dimensions = [.. columns.SelectMany(x => IsDate(x.Column) ? Grains.Select(y => new Choice($"{Text(x.Column.Id)}:{y}", $"{x.Column.Name} ({T("Grain." + y)})", x.Table.Name)) : [new Choice(Text(x.Column.Id), x.Column.Name, x.Table.Name)])];
        Measures = [.. _catalog.Measures.Select(x => new Choice(Text(x.Id), x.Name, x.Table)), .. Dashboard.Owns ? _catalog.Tables.Where(x => x.Kind != TableKind.Calendar).SelectMany(Fresh) : []];
        Start = JsonSerializer.Serialize(new
        {
            document = draft.Document, revision = draft.Dashboard.Revision, workspace = WorkspaceId,
            shapes = DashboardRules.Shapes.ToDictionary(x => x.Kind.ToString()),
            kinds = Enum.GetValues<TileKind>().ToDictionary(x => x.ToString(), BoardTexts.Kind),
            measures = _catalog.Measures.ToDictionary(x => Text(x.Id), x => new { name = x.Name, table = x.TableId ?? columns.Where(y => y.Column.Id == x.ColumnId).Select(y => (long?)y.Table.Id).FirstOrDefault() }),
            dimensions = Dimensions.ToDictionary(x => x.Value, x => x.Label),
            columns = columns.ToDictionary(x => Text(x.Column.Id), x => new { name = x.Column.Name, type = x.Column.Type, table = x.Table.Id, calendar = x.Table.Kind == TableKind.Calendar }),
            periods = BoardTexts.Periods.ToDictionary(x => x.ToString(), x => T("Period." + x)),
            texts = new // {0} stays, js/editor puts the value there
            {
                saved = T("Edit.Saved"), saving = T("Edit.Saving"), waiting = T("Edit.Waiting"), page = T("Edit.Page", "{0}"), all = T("Board.Filter.All"), period = T("Explore.Period"), gone = T("Board.Filter.Gone"), copied = T("Edit.Copied"),
                place = T("Edit.Place", "{0}", "{1}", "{2}", "{3}"), removed = T("Edit.Removed"), empty = T("Explore.NoValue"), lost = T("Tile.Lost"), descending = T("Edit.Sort.Descending", "{0}"), ascending = T("Edit.Sort.Ascending", "{0}"), automatic = T("Edit.Sort.Automatic"),
                failed = T("Tile.Failed"), picture = T("TileKind.Image"), text = T("TileKind.Text"), up = T("Edit.Up", "{0}"), take = T("Edit.Take", "{0}"), down = T("Edit.Down", "{0}"), tile = T("Edit.Tile", "{0}", "{1}"),
                missing = T("Edit.Missing"), none = T("Edit.Trend.None"), another = T("Edit.Add.Another"), measure = T("Edit.Add.Measure"), dimension = T("Edit.Add.Dimension"), pageAdd = T("Edit.Page.Add"), filter = T("Edit.Filter"), roles = new[] { T("Edit.Role.Across"), T("Edit.Role.Up"), T("Edit.Role.Size") }, measures = T("Explore.Measures"), one = T("Edit.OneMeasure"),
            },
            rows = new Dictionary<string, string> { ["Bar"] = T("Edit.Axis"), ["Line"] = T("Edit.Axis"), ["Combo"] = T("Edit.Axis"), ["Ring"] = T("Edit.Slices"), ["Scatter"] = T("Edit.Points"), ["Table"] = T("Edit.Rows"), ["Pivot"] = T("Edit.Rows"), ["Heat"] = T("Edit.Rows") },
            cols = new Dictionary<string, string> { ["Bar"] = T("Edit.Colours"), ["Line"] = T("Edit.Colours"), ["Scatter"] = T("Edit.Colours"), ["Pivot"] = T("Edit.Columns"), ["Heat"] = T("Edit.Columns") },
        }, DashboardDocument.Json);
    }

    /// <summary>Stores the draft. 409: somebody else was faster; 400: the sentence that says what is wrong.</summary>
    public Task<IActionResult> OnPostSaveAsync(string? document, int revision) =>
        AnswerAsync(async () => new { revision = await dashboards.SaveDraftAsync(Person, WorkspaceId, Id, DashboardRules.Read(document), revision, Ct) });

    /// <summary>What is not saved because somebody else was faster becomes a dashboard of its own.</summary>
    public Task<IActionResult> OnPostCopyAsync(string? document) => AnswerAsync(async () =>
    {
        var copy = await dashboards.CreateAsync(Person, WorkspaceId, new DashboardForm(Copy(Dashboard.Name), null, 0), DashboardRules.Read(document), Ct);
        return new { address = $"/w/{WorkspaceId}/dashboards/{copy}/edit" };
    });

    public Task<IActionResult> OnPostPublishAsync(int revision) => AnswerAsync(async () =>
    {
        await dashboards.PublishAsync(Person, WorkspaceId, Id, revision, Ct);
        Flash(T("Edit.Published"));
        return new { address = At() };
    });

    /// <summary>A tile as it would look. Nothing is stored.</summary>
    /// <param name="document">The page with this tile and the filters.</param>
    public async Task<IActionResult> OnPostPreviewAsync(string? document, string? tile)
    {
        try
        {
            var shown = DashboardRules.Read(document);
            var one = shown.Tiles.FirstOrDefault(x => x.Id == tile) ?? throw new NotFoundException();
            return Piece("_Tile", await TileAsync(one, new TilePlace(At("/edit"), null, true), () => tiles.PreviewAsync(Person, WorkspaceId, Id, shown, new TileRequest(tile, []), Ct), async () => await tiles.NamesAsync(await dashboards.ReadingAsync(Person, WorkspaceId, Id, Ct), shown, Ct), log));
        }
        catch (RuleException ex)
        {
            return Wrong(ex);
        }
    }

    public Task<IActionResult> OnPostImageAsync(IFormFile? file) => AnswerAsync(async () =>
    {
        await using var stream = file?.OpenReadStream() ?? throw new RuleException("Dashboard.ImageKind", "Image");
        return new { image = await dashboards.AddImageAsync(Person, WorkspaceId, Id, file.FileName, stream, Ct) };
    });

    public async Task<IActionResult> OnGetImageAsync(long image)
    {
        var (bytes, type) = await dashboards.ImageAsync(Person, WorkspaceId, Id, image, Ct);
        return File(bytes, type);
    }

    /// <summary>Makes the sum or the count somebody has chosen from a column, and gives it back as a measure.</summary>
    /// <param name="choice"><c>Sum:12</c> or <c>Count:t3</c>.</param>
    public Task<IActionResult> OnPostMeasureAsync(string? choice) => AnswerAsync(async () =>
    {
        var catalog = await models.CatalogAsync(Person, WorkspaceId, Ct);
        var parts = (choice ?? "").Split(':');
        var kind = parts.Length == 2 && Enum.TryParse<MeasureKind>(parts[0], out var known) ? known : throw new RuleException("Query.Unknown");
        var table = catalog.Tables.FirstOrDefault(x => "t" + Text(x.Id) == parts[1]);
        var column = catalog.Tables.SelectMany(x => x.Columns).FirstOrDefault(x => Text(x.Id) == parts[1]);
        var name = table?.Name ?? column?.Name ?? throw new RuleException("Query.Unknown");
        string[] names = kind == MeasureKind.Sum ? [name, T("Edit.Name.Sum", name)] : [T("Edit.Name." + kind, name)];
        var measure = await models.BasicMeasureAsync(Person, WorkspaceId, kind, table?.Id, column?.Id, names, Ct);
        return new { id = measure.Id, name = measure.Name, table = measure.TableId };
    });

    /// <summary>The values of a column, for what a filter starts with.</summary>
    public async Task<IActionResult> OnGetValuesAsync(long column, string? q, int page = 1)
    {
        var type = (await models.CatalogAsync(await dashboards.ReadingAsync(Person, WorkspaceId, Id, Ct), Ct)).Tables.SelectMany(x => x.Columns).FirstOrDefault(x => x.Id == column)?.Type ?? throw new NotFoundException();
        var (values, more) = await tiles.ValuesOfColumnAsync(Person, WorkspaceId, Id, column, q, page, Ct);
        return new JsonResult(new { items = values.Select(x => BoardView.Value(x is null ? "" : Values.Text(x), type)).Select(x => new { value = x.Value, name = x.Label }), more });
    }

    /// <summary>Sums and averages of the numbers of a table, and how many rows it has, as far as there is no such measure yet.</summary>
    private IEnumerable<Choice> Fresh(CatalogTable table)
    {
        if (!_catalog.Measures.Any(x => x.Kind == MeasureKind.Count && x.ColumnId is null && x.TableId == table.Id))
        {
            yield return new Choice($"Count:t{Text(table.Id)}", T("Edit.Name.Count", table.Name), T("Edit.New"));
        }

        foreach (var column in table.Columns.Where(x => x.Type is ColumnType.Whole or ColumnType.Decimal))
        {
            foreach (var kind in (MeasureKind[])[MeasureKind.Sum, MeasureKind.Average])
            {
                if (!_catalog.Measures.Any(x => x.Kind == kind && x.ColumnId == column.Id))
                {
                    yield return new Choice($"{kind}:{Text(column.Id)}", T("Edit.Name." + kind, column.Name), T("Edit.New.Of", table.Name));
                }
            }
        }
    }

    private async Task<IActionResult> AnswerAsync(Func<Task<object>> work)
    {
        try
        {
            return new JsonResult(await work());
        }
        catch (RuleException ex)
        {
            return Wrong(ex);
        }
        catch (ConflictException)
        {
            return StatusCode(StatusCodes.Status409Conflict);
        }
    }

    private JsonResult Wrong(RuleException ex) => new(new { text = T(ex.Key, [.. ex.Values]), place = ex.Field }) { StatusCode = StatusCodes.Status400BadRequest };

    private static string Copy(string name)
    {
        var copy = T("Dashboards.Copy", name);
        return copy.Length <= Core.Limits.Name ? copy : name;
    }

    private static bool IsDate(CatalogColumn column) => column.Type is ColumnType.Date or ColumnType.DateTime;

    private static string Text(long number) => number.ToString(CultureInfo.InvariantCulture);
}
