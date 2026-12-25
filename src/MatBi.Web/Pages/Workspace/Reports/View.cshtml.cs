using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Reports;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Reports;

/// <summary>A report: what goes out, to whom, and how it went.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class ViewModel(ReportService reports, DashboardService dashboards, TileService tiles) : WorkspacePage
{
    public ReportView Report { get; private set; } = null!;

    public IReadOnlyList<ReportRunView> Runs { get; private set; } = [];

    /// <summary>The filters in words.</summary>
    public string Filters { get; private set; } = "";

    /// <summary>The name of the page. Null: the whole dashboard.</summary>
    public string? Sheet { get; private set; }

    public bool CanSend => reports.CanSend;

    public bool IsRunning => Runs.Any(x => x.State == RunState.Running || x.Waiting > 0 && x.StartedAt > DateTime.UtcNow.AddMinutes(-2));

    public Task OnGetAsync(long report) => LoadAsync(report);

    public async Task<IActionResult> OnPostSendAsync(long report)
    {
        if (await TryAsync(() => reports.SendToMeAsync(Person, Workspace.Id, report, Ct)))
        {
            Flash(T("Report.OnItsWay", Person.Email));
            return Redirect(Here("/reports/" + report));
        }

        await LoadAsync(report);
        return Page();
    }

    public async Task<IActionResult> OnPostStoreAsync(long report)
    {
        if (await TryAsync(() => reports.StoreNowAsync(Person, Workspace.Id, report, Ct)))
        {
            Flash(T("Report.Drive.OnItsWay"));
            return Redirect(Here("/reports/" + report));
        }

        await LoadAsync(report);
        return Page();
    }

    public async Task<IActionResult> OnPostPauseAsync(long report, bool on)
    {
        await reports.PauseAsync(Person, Workspace.Id, report, on, Ct);
        return Redirect(Here("/reports/" + report));
    }

    private async Task LoadAsync(long report)
    {
        Report = await reports.OpenAsync(Person, Workspace.Id, report, Ct);
        Runs = await reports.RunsAsync(Person, Workspace.Id, report, Ct);
        var content = await dashboards.ContentAsync(Person, Workspace.Id, Report.DashboardId, cancel: Ct);
        var page = content.Document.Pages.FirstOrDefault(x => x.Id == Report.Page);
        Sheet = Report.Page is null ? null : page is null ? T("Report.PageGone.Short") : BoardTexts.Page(content.Document, page);
        try
        {
            var state = BoardState.Read(content.Document, page ?? content.Document.Pages[0], Report.Fields);
            var words = BoardTexts.Chosen(content.Document, page ?? content.Document.Pages[0], state, await tiles.NamesAsync(content, Ct), UiDates.Today).Select(x => $"{x.Name}: {x.Text}").ToList();
            Filters = words.Count == 0 ? T("Pdf.NoFilters") : string.Join(" · ", words);
        }
        catch (RuleException)
        {
            Filters = T("Report.FilterGone.Short");
        }
    }
}
