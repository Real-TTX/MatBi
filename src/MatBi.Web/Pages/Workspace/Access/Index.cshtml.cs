using MatBi.Core.Rights;
using MatBi.Infrastructure.Workspaces;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages.Workspace.Access;

/// <summary>Who may use the workspace.</summary>
[NeedsLevel(WorkspaceLevel.Manage)]
public sealed class IndexModel(WorkspaceService workspaces) : WorkspacePage
{
    public ListView<AccessLine> List { get; private set; } = null!;

    public async Task OnGetAsync() => List = new ListView<AccessLine>(Request, await workspaces.AccessAsync(Person, Workspace.Id, Ct), x => x.Name, x => x.Detail,
        (T("Access.One"), T("Access.Many"), T("Access.Search")));
}
