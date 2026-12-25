using MatBi.Core.Rights;
using MatBi.Infrastructure.Reports;
using MatBi.Infrastructure.Sources;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Reports;

/// <summary>Chooses the folder in the own MatDrive the files of a report are stored in as well, or ends that.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class DriveModel(ReportService reports, DriveService drives) : WorkspacePage
{
    [BindProperty(SupportsGet = true)]
    public long Report { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? Folder { get; set; }

    public ReportView Shown { get; private set; } = null!;

    public DrivePicker Picker { get; private set; } = null!;

    public string At(long? folder) => Here(FormattableString.Invariant($"/reports/{Report}/drive{(folder is null ? "" : $"?folder={folder}")}"));

    public Task OnGetAsync() => LoadAsync();

    public Task<IActionResult> OnPostAsync() => StoreAsync(async () => await drives.LookAsync(Person, Folder, Ct));

    public Task<IActionResult> OnPostEndAsync() => StoreAsync(() => Task.FromResult<DriveFolder?>(null));

    private async Task<IActionResult> StoreAsync(Func<Task<DriveFolder?>> folder)
    {
        if (await TryAsync(async () => await reports.StoreInAsync(Person, Workspace.Id, Report, await folder(), Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect(Here("/reports/" + Report));
        }

        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        Shown = await reports.OpenAsync(Person, Workspace.Id, Report, Ct);
        Picker = await DrivePicker.ReadAsync(drives, Person, Folder, false, At, ex => AddError(null, T(ex.Key, [.. ex.Values])), Ct);
    }
}
