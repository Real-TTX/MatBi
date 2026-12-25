using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Model;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace MatBi.Web.Infrastructure;

/// <summary>A dashboard with its tiles, as the pages for people and those for links draw it (<c>_Board</c>).</summary>
/// <param name="State">What the script starts with: the fields of the address that hold here.</param>
/// <param name="Home">The address of the page.</param>
/// <param name="Older">The version in the address, when it is not the one everybody sees.</param>
/// <param name="Edits">Whether an empty page says how to fill it.</param>
public sealed record BoardScene(DashboardContent Shown, BoardView Board, string State, string Home, string? Older, bool Edits);

/// <summary>What the pages around a dashboard have in common, whoever looks at it.</summary>
public abstract class BoardPage : PortalPage
{
    /// <summary>The address with what was chosen in it.</summary>
    protected TileRequest Asked(string? tile) => new(tile, [.. Request.Query.Select(x => new KeyValuePair<string, IReadOnlyList<string>>(x.Key, [.. x.Value.Select(y => y ?? "")]))]);

    /// <summary>A piece of a page for the script.</summary>
    protected PartialViewResult Piece<T>(string name, T model) => new() { ViewName = name, ViewData = new ViewDataDictionary<T>(ViewData, model) };

    /// <summary>The frame of a dashboard with its filters. What the address chooses and does not exist is left out, and a sentence says so.</summary>
    protected async Task<BoardScene> SceneAsync(DashboardContent shown, TileService tiles, string? pageId, string home, string? older, bool edits)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(tiles);
        var page = shown.Document.Pages.FirstOrDefault(x => x.Id == pageId) ?? shown.Document.Pages[0];
        var (state, text) = (new BoardState(), "");
        try
        {
            state = BoardState.Read(shown.Document, page, Asked(null).Fields);
            text = Request.QueryString.Value?.TrimStart('?') ?? "";
        }
        catch (RuleException ex)
        {
            state = BoardState.Read(shown.Document, page, []);
            AddError(null, T(ex.Key, [.. ex.Values]));
        }

        return new BoardScene(shown, new BoardView(shown.Document, page, state, await tiles.NamesAsync(shown, Ct), new TilePlace(home + "/data", string.IsNullOrEmpty(older) ? $"{shown.Number}" : older)), text, home, older, edits);
    }

    /// <summary>A tile with its numbers, or with the sentence that says what is wrong. One that fails never takes the others with it.</summary>
    protected async Task<TileView> TileAsync(DashboardTile tile, TilePlace place, Func<Task<TileData>> read, Func<Task<BoardNames>> names, ILogger log)
    {
        ArgumentNullException.ThrowIfNull(tile);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(names);
        string problem;
        try
        {
            var data = await read();
            return new TileView(tile, data.Names, place, data);
        }
        catch (RuleException ex)
        {
            problem = T(ex.Key, [.. ex.Values]);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or NotFoundException or ForbiddenException or ConflictException))
        {
            Failed(log, tile.Id, ex);
            problem = T("Tile.Failed");
        }

        return new TileView(tile, await names(), place, null, problem);
    }

    private static readonly Action<ILogger, string, Exception?> Failed = LoggerMessage.Define<string>(LogLevel.Error, new EventId(1, "TileFailed"), "The tile {Tile} could not be shown.");
}

/// <summary>What the tiles of a dashboard ask for, piece by piece. Who may ask says the page that is made of it.</summary>
public abstract class BoardDataPage(DashboardService dashboards, TileService tiles, ILogger log) : BoardPage
{
    [BindProperty(SupportsGet = true)]
    public string? Version { get; set; }

    /// <summary>The address of the dashboard.</summary>
    protected abstract string Home { get; }

    /// <summary>The dashboard in the version of the address, with the access checked.</summary>
    /// <exception cref="ConflictException">Another version is published by now.</exception>
    protected abstract Task<DashboardContent> ContentAsync();

    public IActionResult OnGet() => Redirect(Home);

    /// <summary>One tile. What goes wrong stands in the tile.</summary>
    public async Task<IActionResult> OnGetTileAsync(string? tile)
    {
        try
        {
            var content = await ContentAsync();
            var one = content.Document.Tiles.FirstOrDefault(x => x.Id == tile) ?? throw new NotFoundException();
            return Piece("_Tile", await TileAsync(one, Place(content), () => tiles.TileAsync(content, Asked(tile), Ct), () => tiles.NamesAsync(content, Ct), log));
        }
        catch (ConflictException)
        {
            return Newer();
        }
    }

    /// <summary>What was chosen, as words above the tiles.</summary>
    public async Task<IActionResult> OnGetBarAsync(string? p)
    {
        try
        {
            var content = await ContentAsync();
            var page = content.Document.Pages.FirstOrDefault(x => x.Id == p) ?? content.Document.Pages[0];
            return Piece("_Bar", new BoardView(content.Document, page, BoardState.Read(content.Document, page, Asked(null).Fields), await tiles.NamesAsync(content, Ct), Place(content)));
        }
        catch (ConflictException)
        {
            return Newer();
        }
        catch (RuleException)
        {
            return StatusCode(StatusCodes.Status400BadRequest);
        }
    }

    /// <summary>The rows behind a value, or behind everything the tile shows.</summary>
    /// <param name="v">For each dimension the value, <c>0:Nord</c>.</param>
    /// <param name="m">The place of the measure.</param>
    /// <param name="n">The page.</param>
    public async Task<IActionResult> OnGetRowsAsync(string? tile, IReadOnlyList<string>? v, int m, int n = 1)
    {
        try
        {
            return Piece("_Behind", (await tiles.RowsAsync(await ContentAsync(), Asked(tile), [.. (v ?? []).Select(x => x ?? "")], m, n, Ct), (string?)null));
        }
        catch (RuleException ex)
        {
            return Piece("_Behind", ((RowsBehind?)null, (string?)T(ex.Key, [.. ex.Values])));
        }
        catch (ConflictException)
        {
            return Newer();
        }
    }

    /// <summary>The choices of a list above the tiles.</summary>
    public async Task<IActionResult> OnGetValuesAsync(string? filter, string? q, int page = 1)
    {
        try
        {
            var content = await ContentAsync();
            var type = (await tiles.NamesAsync(content, Ct)).Columns.GetValueOrDefault(content.Document.Filters.FirstOrDefault(x => x.Id == filter)?.Column ?? 0)?.Type ?? ColumnType.Text;
            var (values, more) = await tiles.ValuesAsync(content, filter, q, page, Ct);
            return new JsonResult(new { items = values.Select(x => BoardView.Value(x is null ? "" : Values.Text(x), type)).Select(x => new { value = x.Value, name = x.Label }), more });
        }
        catch (ConflictException)
        {
            return Newer();
        }
    }

    public async Task<IActionResult> OnGetImageAsync(string? tile)
    {
        try
        {
            var (bytes, type) = await dashboards.ImageAsync(await ContentAsync(), tile, Ct);
            return File(bytes, type);
        }
        catch (ConflictException)
        {
            return Newer();
        }
    }

    /// <summary>Whether there are files to take away here.</summary>
    protected virtual bool Files => false;

    private TilePlace Place(DashboardContent content) => new(Home + "/data", Version) { Rows = content.Rows, Files = Files };

    /// <summary>Meanwhile another version was published: the script loads the page anew.</summary>
    private StatusCodeResult Newer() => StatusCode(StatusCodes.Status205ResetContent);
}
