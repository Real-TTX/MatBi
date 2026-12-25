using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Reports;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages.Workspace.Reports;

/// <summary>One time a report went out: who has got it, and why somebody has not.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class RunModel(ReportService reports) : WorkspacePage
{
    public ReportView Report { get; private set; } = null!;

    public ReportRunView Run { get; private set; } = null!;

    public IReadOnlyList<DeliveryView> Lines { get; private set; } = [];

    public bool IsRunning => Run.State == RunState.Running || Run.Waiting > 0 && Run.StartedAt > DateTime.UtcNow.AddMinutes(-2);

    public async Task OnGetAsync(long report, long run)
    {
        Report = await reports.OpenAsync(Person, Workspace.Id, report, Ct);
        (Run, Lines) = await reports.RunAsync(Person, Workspace.Id, report, run, Ct);
    }
}
