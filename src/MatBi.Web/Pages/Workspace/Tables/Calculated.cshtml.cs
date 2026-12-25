using System.Globalization;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Tables;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;

namespace MatBi.Web.Pages.Workspace.Tables;

/// <summary>A table that is the result of a query: what it is made of, whether it is up to date, and who may see it.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class CalculatedModel(ModelService models, CalculatedTableService tables, TableService all) : WorkspacePage
{
    [BindProperty(SupportsGet = true)]
    public string Line { get; set; } = "";

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    public bool Fresh => Line == "new";

    /// <summary>What is stored; null for a new table.</summary>
    public CalculatedView? Stored { get; private set; }

    public QuerySelection Selection { get; private set; } = null!;

    public bool MayRelease => Workspace.Level >= WorkspaceLevel.Manage;

    public string? Problem => Stored?.Problem is { } key ? T(key, [.. Stored.ProblemValues]) : null;

    private long Id => long.TryParse(Line, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : throw new NotFoundException();

    public Task OnGetAsync() => LoadAsync(true, Request.Query);

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadAsync(false, Request.Form);
        var id = 0L;
        if (await TryAsync(async () => id = await tables.SaveAsync(Person, Workspace.Id, Fresh ? 0 : Id, new CalculatedForm(Name, Description, Selection.Query(), Version), Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect(Here((await tables.OpenAsync(Person, Workspace.Id, id, Ct)).Problem is null ? $"/tables/{id}" : $"/tables/calculated/{id}"));
        }

        if (Conflicted)
        {
            await LoadAsync(true, Request.Query);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostRefreshAsync()
    {
        await tables.RefreshNowAsync(Person, Workspace.Id, Id, Ct);
        return Redirect(Here($"/tables/calculated/{Id}"));
    }

    public async Task<IActionResult> OnPostReleaseAsync(bool release)
    {
        await tables.ReleaseAsync(Person, Workspace.Id, Id, release, Ct);
        Flash(T("Page.Saved"));
        return Redirect(Here($"/tables/calculated/{Id}"));
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        ModelState.Clear();
        if (await TryAsync(() => all.DeleteAsync(Person, Workspace.Id, Id, Ct)))
        {
            Flash(T("Page.Deleted"));
            return Redirect(Here("/tables"));
        }

        await LoadAsync(true, Request.Query);
        return Page();
    }

    private async Task LoadAsync(bool values, IEnumerable<KeyValuePair<string, StringValues>> fields)
    {
        var catalog = await models.CatalogAsync(Person, Workspace.Id, Ct);
        Stored = Fresh ? null : await tables.OpenAsync(Person, Workspace.Id, Id, Ct);
        Selection = Stored is null || !values ? new QuerySelection(catalog, fields.Where(x => x.Key != "n")) : new QuerySelection(catalog, Stored.Query);
        if (values && Stored is not null)
        {
            (Name, Description, Version) = (Stored.Name, Stored.Description, Stored.Version);
        }
    }
}
