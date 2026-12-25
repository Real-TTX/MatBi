using System.Globalization;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Reports;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Reports;

/// <summary>Makes a report for a dashboard (<c>/reports/new/edit?dashboard=3</c>, with the filters of its address) or changes one.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class EditModel(ReportService reports, DashboardService dashboards, TileService tiles, LinkService links, ModelAi ai) : PlanPage
{
    [BindProperty(SupportsGet = true)]
    public string Report { get; set; } = "";

    [BindProperty(SupportsGet = true)]
    public long Dashboard { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? PageId { get; set; }

    [BindProperty]
    public bool Pdf { get; set; } = true;

    [BindProperty]
    public bool Excel { get; set; }

    [BindProperty]
    public bool Csv { get; set; }

    [BindProperty]
    public bool Figures { get; set; } = true;

    [BindProperty]
    public bool Summary { get; set; }

    /// <summary>Whether the AI may put the numbers into words here, or was allowed to when the report was set up.</summary>
    public bool Words { get; private set; }

    /// <summary>The recipients, with commas between them.</summary>
    [BindProperty]
    public string? Who { get; set; }

    /// <summary>One address in a line.</summary>
    [BindProperty]
    public string? Addresses { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    public bool Fresh => Report == "new";

    public string Title { get; private set; } = "";

    /// <summary>For a new report without a dashboard: what there is to choose from.</summary>
    public IReadOnlyList<DashboardView> Dashboards { get; private set; } = [];

    /// <summary>The filters. Null: a dashboard has to be chosen first.</summary>
    public BoardView? Board { get; private set; }

    public string BoardName { get; private set; } = "";

    public IReadOnlyList<Choice> Sheets { get; private set; } = [];

    public IReadOnlyList<Choice> People { get; private set; } = [];

    /// <summary>What an address without an account gets. Null: only those who manage the workspace enter such addresses.</summary>
    public string? Outside { get; private set; }

    public override IReadOnlyList<Schedule> Kinds => [Schedule.Daily, Schedule.Weekly, Schedule.Monthly];

    private long Id => long.TryParse(Report, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    public Task OnGetAsync()
    {
        if (Fresh)
        {
            (Schedule, TimeOfDay, Who) = (Schedule.Weekly, "07:00", "p" + Person.Id);
        }

        return LoadAsync(true);
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var id = 0L;
        if (await TryAsync(async () =>
        {
            var content = await dashboards.ContentAsync(Person, Workspace.Id, await DashboardAsync(), cancel: Ct);
            var form = new ReportForm(Name, PageId, FilterFields.Read(content.Document, Request.Form), Pdf, Excel, Figures, Summary, ReadPlan(), (Who ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                Request.Form.ContainsKey(nameof(Addresses)) ? (Addresses ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : null, Version, Csv);
            id = await reports.SaveAsync(Person, Workspace.Id, Known(), Dashboard, form, Ct);
        }))
        {
            Flash(T("Page.Saved"));
            return Redirect(Here("/reports/" + id));
        }

        await LoadAsync(Conflicted);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await reports.DeleteAsync(Person, Workspace.Id, Known(), Ct);
        Flash(T("Page.Deleted"));
        return Redirect(Here("/reports"));
    }

    private long Known() => Fresh || Id > 0 ? Id : throw new NotFoundException();

    /// <summary>The dashboard of a report that exists never changes, whatever the form says.</summary>
    private async Task<long> DashboardAsync() => Dashboard = Fresh ? Dashboard : (await reports.OpenAsync(Person, Workspace.Id, Known(), Ct)).DashboardId;

    private async Task LoadAsync(bool values)
    {
        Words = await ai.MaySummariseAsync(Workspace.Id, Ct);
        IReadOnlyDictionary<string, IReadOnlyList<string>> fields = Request.HasFormContentType ? new Dictionary<string, IReadOnlyList<string>>()
            : Request.Query.Where(x => x.Key == "all" || x.Key.StartsWith("f.", StringComparison.Ordinal)).ToDictionary(x => x.Key, x => (IReadOnlyList<string>)[.. x.Value.Select(y => y ?? "")]);
        if (!Fresh)
        {
            var report = await reports.OpenAsync(Person, Workspace.Id, Known(), Ct);
            (Title, Dashboard) = (report.Name, report.DashboardId);
            People = [.. report.Audience.Select(Choice)];
            if (values)
            {
                (Name, PageId, Pdf, Excel, Csv, Figures, Summary, Version, fields) = (report.Name, report.Page, report.Pdf, report.Excel, report.Csv, report.Figures, report.Summary, report.Version, report.Fields);
                (Who, Addresses) = (string.Join(',', report.Audience.Select(x => x.Key)), string.Join('\n', report.Addresses));
                Show(report.Plan);
            }
        }

        Words |= Summary;
        if (Dashboard == 0)
        {
            Dashboards = [.. (await dashboards.ListAsync(Person, Workspace.Id, cancel: Ct)).Where(x => x.Published is not null)];
            return;
        }

        var content = await dashboards.ContentAsync(Person, Workspace.Id, Dashboard, cancel: Ct);
        BoardName = content.Dashboard.Name;
        Sheets = [new Choice("", T("Report.AllPages")), .. content.Document.Pages.Select(x => new Choice(x.Id, BoardTexts.Page(content.Document, x)))];
        if (values && Fresh)
        {
            (Name, PageId) = (BoardName, content.Document.Pages.Any(x => x.Id == Request.Query["p"]) ? Request.Query["p"].ToString() : "");
        }

        People = [.. (await reports.ChoicesAsync(Person, Workspace.Id, Dashboard, Ct)).Select(Choice).Concat(People).DistinctBy(x => x.Value)];
        if (Workspace.Level >= WorkspaceLevel.Manage)
        {
            Outside = await links.AllowedAsync(Ct) ? T("Report.Addresses.Hint") + " " + BoardTexts.Shows(await reports.OutsideAsync(Person, Workspace.Id, Dashboard, Ct)) : T("Report.LinksOff.Hint");
        }

        var state = new BoardState();
        try
        {
            state = BoardState.Read(content.Document, content.Document.Pages[0], Request.HasFormContentType && !values ? FilterFields.Read(content.Document, Request.Form) : fields);
        }
        catch (RuleException)
        {
            // a filter that no longer exists: the form shows those there are now
        }

        Board = new BoardView(content.Document, content.Document.Pages[0], state, await tiles.NamesAsync(content, Ct), new TilePlace(Here($"/dashboards/{Dashboard}/data"), $"{content.Number}"));
    }

    private static Choice Choice(MatBi.Infrastructure.Workspaces.AccessChoice x) => new(x.Key, x.Name, x.IsGroup ? T("Access.Group") : x.Detail);
}
