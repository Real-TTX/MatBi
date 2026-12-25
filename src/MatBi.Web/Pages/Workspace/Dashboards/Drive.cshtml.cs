using MatBi.Core.Dashboards;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Sources;
using MatBi.Web.Documents;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Dashboards;

/// <summary>Stores a dashboard as PDF or Excel file in a folder of the own MatDrive, with what is chosen in it right now.</summary>
[NeedsDashboard(WorkspaceLevel.View)]
public sealed class DriveModel(DashboardService dashboards, PrintService print, DriveService drives) : DashboardPageModel
{
    [BindProperty(SupportsGet = true)]
    public long? Folder { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Version { get; set; }

    [BindProperty(SupportsGet = true, Name = "p")]
    public string? PageId { get; set; }

    /// <summary>page, all or excel.</summary>
    [BindProperty]
    public string What { get; set; } = "page";

    public IReadOnlyList<Choice> Choices { get; private set; } = [];

    public DrivePicker Picker { get; private set; } = null!;

    /// <summary>The dashboard with what is chosen in it.</summary>
    public string Home => At() + Chosen();

    public string At(long? folder) => At("/drive") + Chosen(folder);

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostAsync()
    {
        var path = "";
        if (await TryAsync(async () =>
        {
            var content = await ContentAsync();
            var page = content.Document.Pages.FirstOrDefault(x => x.Id == PageId) ?? content.Document.Pages[0];
            var (excel, all) = (What == "excel", What != "page");
            var board = await print.ReadAsync(content, all ? null : page.Id, Asked(null).Fields, page.Id, excel ? PrintService.LinesInFile : PrintService.LinesOnPaper, Ct);
            path = await drives.StoreAsync(Person, Folder, FileNames.Of(excel ? "xlsx" : "pdf", UiDates.Today, content.Dashboard.Name, all || content.Document.Pages.Count == 1 ? "" : page.Name), excel ? BoardBook.Write(board) : BoardPdf.Write(board), Ct);
        }))
        {
            Flash(T("Drive.Stored", path));
            return Redirect(Home);
        }

        await LoadAsync();
        return Page();
    }

    private Task<DashboardContent> ContentAsync() => dashboards.ContentAsync(Person, WorkspaceId, Id, Version, Ct);

    private async Task LoadAsync()
    {
        var several = (await ContentAsync()).Document.Pages.Count > 1;
        Choices = [new("page", T(several ? "File.Pdf.Page" : "File.Pdf")), .. several ? [new Choice("all", T("File.Pdf.All"))] : Array.Empty<Choice>(), new("excel", T(several ? "File.Excel.All" : "File.Excel"))];
        Picker = await DrivePicker.ReadAsync(drives, Person, Folder, false, At, ex => AddError(null, T(ex.Key, [.. ex.Values])), Ct);
    }

    /// <summary>What the address of the dashboard says, with another folder or none.</summary>
    private string Chosen(long? folder = null)
    {
        var fields = Request.Query.Where(x => x.Key is not ("folder" or "handler")).SelectMany(x => x.Value.Select(y => KeyValuePair.Create(x.Key, (string?)y)));
        return QueryString.Create(folder is null ? fields : fields.Append(new("folder", FormattableString.Invariant($"{folder}")))).Value ?? "";
    }
}
