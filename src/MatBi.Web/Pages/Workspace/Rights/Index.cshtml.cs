using MatBi.Core.Rights;
using MatBi.Infrastructure.Model;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages.Workspace.Rights;

/// <summary>Who may see which rows.</summary>
[NeedsLevel(WorkspaceLevel.Manage)]
public sealed class IndexModel(RowRuleService rules) : WorkspacePage
{
    public ListView<RowRuleView> List { get; private set; } = null!;

    public async Task OnGetAsync() =>
        List = new ListView<RowRuleView>(Request, await rules.ListAsync(Person, Workspace.Id, Ct), x => $"{x.Who} {x.Table}", x => $"{x.Column} {string.Join(" ", x.Values)}", (T("RowRule.One"), T("RowRule.Many"), T("RowRule.Search")));
}
