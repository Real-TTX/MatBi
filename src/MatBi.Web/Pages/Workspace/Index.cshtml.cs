using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Tables;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages.Workspace;

/// <summary>A workspace: its dashboards and what they are made of.</summary>
[NeedsLevel(WorkspaceLevel.View)]
public sealed class IndexModel(TableService tables, DashboardService dashboards) : WorkspacePage
{
    private const int Most = 12;

    public IReadOnlyList<DashboardView> Dashboards { get; private set; } = [];

    public IReadOnlyList<TableView> Tables { get; private set; } = [];

    public EmptyStateModel Empty => Workspace.Level >= WorkspaceLevel.Edit
        ? new EmptyStateModel("table", T("Table.Empty"), T("Table.Empty.Text"), true, Here("/tables/file"), T("Table.FromFile"))
        : new EmptyStateModel("table", T("Workspace.Empty"), T("Workspace.Empty.Wait"), true);

    public async Task OnGetAsync()
    {
        Tables = [.. (await tables.ListAsync(Person, Workspace.Id, Ct)).OrderByDescending(x => x.LoadedAt).Take(Most)];
        Dashboards = [.. (await dashboards.ListAsync(Person, Workspace.Id, cancel: Ct)).Take(Most)];
    }
}
