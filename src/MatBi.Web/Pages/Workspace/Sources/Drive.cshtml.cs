using MatBi.Core.Rights;
using MatBi.Infrastructure.Sources;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Sources;

/// <summary>Chooses a CSV or Excel file, or a folder of them, in the own MatDrive: for a new source, or for the one in the address.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class DriveModel(DriveService drives, DataSourceService sources) : WorkspacePage
{
    [BindProperty(SupportsGet = true)]
    public long? Folder { get; set; }

    /// <summary>The source that reads another file from now on. 0 for a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public long Source { get; set; }

    public string? Name { get; private set; }

    public DrivePicker Picker { get; private set; } = null!;

    public string At(long? folder) => Here(FormattableString.Invariant($"/sources/drive?source={Source}{(folder is null ? "" : $"&folder={folder}")}"));

    public Task OnGetAsync() => LoadAsync();

    /// <param name="item">The file. Null: the folder that is shown.</param>
    public async Task<IActionResult> OnPostAsync(long? item)
    {
        var id = 0L;
        if (await TryAsync(async () => id = await drives.ChooseAsync(Person, Workspace.Id, Source, item ?? Folder, item is null, Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect(Source == 0 ? Here("/imports/new/edit?from=" + id) : Here("/sources/" + id));
        }

        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        Name = Source == 0 ? null : (await sources.OpenAsync(Person, Workspace.Id, Source, Ct)).Name;
        Picker = await DrivePicker.ReadAsync(drives, Person, Folder, true, At, ex => AddError(null, T(ex.Key, [.. ex.Values])), Ct);
    }
}
