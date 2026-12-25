using MatBi.Core.Rights;
using MatBi.Infrastructure.Tables;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages.Workspace.Tables;

/// <summary>The tables of the workspace.</summary>
[NeedsLevel(WorkspaceLevel.View)]
public sealed class IndexModel(TableService tables) : WorkspacePage
{
    public ListView<TableView> List { get; private set; } = null!;

    public bool MayEdit => Workspace.Level >= WorkspaceLevel.Edit;

    public async Task OnGetAsync() => List = new ListView<TableView>(Request, await tables.ListAsync(Person, Workspace.Id, Ct), x => x.Name, x => x.Description, (T("Table.One"), T("Table.Many"), T("Table.Search")));
}
