using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Dashboards;

/// <summary>What a dashboard is called, and what can be done with all of it.</summary>
[NeedsDashboard(WorkspaceLevel.Edit)]
public sealed class SettingsModel(DashboardService dashboards) : DashboardPageModel
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    public void OnGet() => Load();

    public async Task<IActionResult> OnPostAsync()
    {
        if (await TryAsync(() => dashboards.SaveAsync(Person, WorkspaceId, Id, new DashboardForm(Name, Description, Version), Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect(At());
        }

        if (Conflicted)
        {
            Load();
        }

        return Page();
    }

    public async Task<IActionResult> OnPostDuplicateAsync()
    {
        var copy = await dashboards.DuplicateAsync(Person, WorkspaceId, Id, x => T("Dashboards.Copy", x), Ct);
        Flash(T("Dashboards.Copied"));
        return Redirect($"/w/{WorkspaceId}/dashboards/{copy}/edit");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await dashboards.DeleteAsync(Person, WorkspaceId, Id, Ct);
        Flash(T("Page.Deleted"));
        return Redirect(List.Url);
    }

    private void Load() => (Name, Description, Version) = (Dashboard.Name, Dashboard.Description, Dashboard.Version);
}
