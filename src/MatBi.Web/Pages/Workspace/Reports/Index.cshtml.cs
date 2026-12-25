using MatBi.Core.Rights;
using MatBi.Infrastructure.Reports;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages.Workspace.Reports;

/// <summary>What goes out by mail, and when.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class IndexModel(ReportService reports) : WorkspacePage
{
    public ListView<ReportView> List { get; private set; } = null!;

    public bool CanSend => reports.CanSend;

    public async Task OnGetAsync() => List = new ListView<ReportView>(Request, await reports.ListAsync(Person, Workspace.Id, Ct), x => x.Name, x => x.Dashboard, (T("Report.One"), T("Report.Many"), T("Report.Search")));
}
