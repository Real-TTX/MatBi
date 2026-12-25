using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Dashboards;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages.Workspace.Dashboards;

/// <summary>The dashboards of the workspace.</summary>
[NeedsLevel(WorkspaceLevel.View)]
public sealed class IndexModel(DashboardService dashboards, ModelAi ai) : WorkspacePage
{
    public ListView<DashboardView> List { get; private set; } = null!;

    public bool Edits => Workspace.Level >= WorkspaceLevel.Edit;

    /// <summary>Whether the AI can draft one.</summary>
    public bool Drafts { get; private set; }

    public EmptyStateModel Empty => Edits ? new("dashboard", T("Dashboards.Empty"), T("Dashboards.Empty.Text"), true, Here("/dashboards/new"), T("Dashboards.New")) : new("dashboard", T("Dashboards.Empty"), T("Dashboards.Empty.Wait"), true);

    public async Task OnGetAsync()
    {
        List = new ListView<DashboardView>(Request, await dashboards.ListAsync(Person, Workspace.Id, cancel: Ct), x => x.Name, x => x.Description, (T("Dashboards.One"), T("Dashboards.Many"), T("Dashboards.Search")));
        Drafts = Edits && await ai.IsAvailableAsync(Ct);
    }
}
