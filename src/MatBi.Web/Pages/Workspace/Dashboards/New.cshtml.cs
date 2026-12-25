using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Dashboards;

/// <summary>A new dashboard gets a name and then opens in the editor.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class NewModel(DashboardService dashboards) : WorkspacePage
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
        return await TryAsync(async () => id = await dashboards.CreateAsync(Person, Workspace.Id, new DashboardForm(Name, Description, 0), cancel: Ct)) ? Redirect(Here($"/dashboards/{id}/edit")) : Page();
    }
}
