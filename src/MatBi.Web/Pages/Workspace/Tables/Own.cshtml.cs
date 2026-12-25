using MatBi.Core.Rights;
using MatBi.Infrastructure.Tables;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Tables;

/// <summary>A new table to fill by hand. Its columns come next.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class OwnModel(OwnTableService tables) : WorkspacePage
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var id = 0L;
        return await TryAsync(async () => id = await tables.CreateAsync(Person, Workspace.Id, Name, Description, Ct)) ? Redirect(Here($"/tables/{id}/columns/new")) : Page();
    }
}
