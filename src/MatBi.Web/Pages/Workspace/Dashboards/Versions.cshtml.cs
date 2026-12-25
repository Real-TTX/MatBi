using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Dashboards;

/// <summary>What was published, and the way back to it.</summary>
[NeedsDashboard(WorkspaceLevel.Edit)]
public sealed class VersionsModel(DashboardService dashboards) : DashboardPageModel
{
    public IReadOnlyList<VersionLine> Versions { get; private set; } = [];

    public async Task OnGetAsync() => Versions = await dashboards.VersionsAsync(Person, WorkspaceId, Id, Ct);

    /// <summary>Puts an earlier version into the draft. Nobody sees it before it is published.</summary>
    public async Task<IActionResult> OnPostRestoreAsync(int number, int revision)
    {
        if (await TryAsync(() => dashboards.RestoreAsync(Person, WorkspaceId, Id, number, revision, Ct)))
        {
            Flash(T("Versions.Restored", number));
            return Redirect(At("/edit"));
        }

        await OnGetAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostDiscardAsync(int revision)
    {
        if (await TryAsync(() => dashboards.DiscardAsync(Person, WorkspaceId, Id, revision, Ct)))
        {
            Flash(T("Versions.Discarded"));
            return Redirect(At());
        }

        await OnGetAsync();
        return Page();
    }
}
