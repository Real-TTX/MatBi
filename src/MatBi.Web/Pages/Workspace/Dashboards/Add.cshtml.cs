using System.Globalization;
using MatBi.Core.Dashboards;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Model;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Dashboards;

/// <summary>What stands on the page "Explore" becomes a tile, in a dashboard that is there or in a new one.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class AddModel(DashboardService dashboards, ModelService models, QueryService queries) : WorkspacePage
{
    private const string New = "new";

    /// <summary>The number of a dashboard, or "new".</summary>
    [BindProperty]
    public string Board { get; set; } = New;

    [BindProperty]
    public string? Name { get; set; }

    /// <summary>Of the tile. Empty: it says by itself what it shows.</summary>
    [BindProperty]
    public string? Title { get; set; }

    public QuerySelection Selection { get; private set; } = null!;

    public IReadOnlyList<Choice> Boards { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync();
        Board = Boards[0].Value;
        return Selection.IsEmpty ? Redirect(Here("/explore")) : Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadAsync();
        var (board, tile) = (0L, "");
        var done = await TryAsync(async () =>
        {
            await queries.CheckAsync(Person, Workspace.Id, Selection.Query(), Ct);
            var shown = Selection.Tile("t1") with { Title = Title };
            if (Board == New)
            {
                (board, tile) = (await dashboards.CreateAsync(Person, Workspace.Id, new DashboardForm(Name, null, 0), new DashboardDocument { Pages = [new DashboardPage { Id = "p1", Tiles = [shown] }] }, Ct), "t1");
            }
            else
            {
                board = long.TryParse(Board, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : throw new NotFoundException();
                tile = await dashboards.AddTileAsync(Person, Workspace.Id, board, shown, Ct);
            }
        });
        return done ? Redirect(Here($"/dashboards/{board}/edit?t={tile}")) : Page();
    }

    private async Task LoadAsync()
    {
        Selection = new QuerySelection(await models.CatalogAsync(Person, Workspace.Id, Ct), Request.Query);
        Boards = [.. (await dashboards.ListAsync(Person, Workspace.Id, cancel: Ct)).Where(x => x.Edits).Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), x.Name)), new(New, T("Dashboards.New"))];
    }
}
