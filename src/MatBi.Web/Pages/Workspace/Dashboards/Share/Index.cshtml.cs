using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Workspaces;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Dashboards.Share;

/// <summary>Who may see this dashboard.</summary>
[NeedsDashboard(WorkspaceLevel.Manage)]
public sealed class IndexModel(DashboardAccessService access, LinkService links) : DashboardPageModel
{
    /// <summary>Only the people of the list.</summary>
    [BindProperty]
    public bool Limited { get; set; }

    public IReadOnlyList<AccessLine> People { get; private set; } = [];

    public IReadOnlyList<Choice> Seen { get; } = [new("false", T("Share.Seen.All"), T("Share.Seen.All.Text")), new("true", T("Share.Seen.Named"), T("Share.Seen.Named.Text"))];

    public IReadOnlyList<LinkView> Links { get; private set; } = [];

    /// <summary>Whether the administrator allows links without signing in.</summary>
    public bool LinksWork { get; private set; }

    public async Task OnGetAsync() => (Limited, People, Links, LinksWork) = (Dashboard.Limited, await access.ListAsync(Person, WorkspaceId, Id, Ct), await links.ListAsync(Person, WorkspaceId, Id, Ct), await links.AllowedAsync(Ct));

    public async Task<IActionResult> OnPostAsync()
    {
        if (await TryAsync(() => access.LimitAsync(Person, WorkspaceId, Id, Limited, Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect(At("/share"));
        }

        await OnGetAsync();
        return Page();
    }
}
