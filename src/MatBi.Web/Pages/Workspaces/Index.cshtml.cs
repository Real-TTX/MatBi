using MatBi.Infrastructure.Workspaces;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspaces;

/// <summary>The workspaces somebody may see.</summary>
[SignedIn]
public sealed class IndexModel(WorkspaceService workspaces) : PersonPage
{
    public ListView<WorkspaceView> List { get; private set; } = null!;

    public async Task OnGetAsync() => List = new ListView<WorkspaceView>(Request, await workspaces.ListAsync(Person, cancel: Ct), x => x.Name, x => x.Description,
        (T("Nav.Workspace"), T("Nav.Workspaces"), T("Workspace.Search")));
}
