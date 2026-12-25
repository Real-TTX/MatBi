using System.Globalization;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Dashboards.Share;

/// <summary>Gives this dashboard to somebody (<c>/share/new</c>) or changes what they may do with it.</summary>
[NeedsDashboard(WorkspaceLevel.Manage)]
public sealed class EditModel(DashboardAccessService access) : DashboardPageModel
{
    [BindProperty]
    public string? Who { get; set; }

    [BindProperty]
    public WorkspaceLevel Level { get; set; } = WorkspaceLevel.View;

    [BindProperty]
    public uint Version { get; set; }

    [BindProperty(SupportsGet = true)]
    public string Entry { get; set; } = "";

    public bool Fresh => Entry == "new";

    public string Name { get; private set; } = "";

    public IReadOnlyList<Choice> Choices { get; private set; } = [];

    public IReadOnlyList<Choice> Levels { get; } = [.. new[] { WorkspaceLevel.View, WorkspaceLevel.Edit }.Select(x => new Choice(x.ToString(), T("Level." + x), T($"Share.{x}.Text")))];

    private long Number => long.TryParse(Entry, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    public Task OnGetAsync() => LoadAsync(true);

    public async Task<IActionResult> OnPostAsync()
    {
        if (await TryAsync(() => Fresh ? access.ShareAsync(Person, WorkspaceId, Id, Who, Level, Ct) : access.ChangeAsync(Person, WorkspaceId, Id, Number, Level, Version, Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect(At("/share"));
        }

        await LoadAsync(Conflicted);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await access.RemoveAsync(Person, WorkspaceId, Id, Number, Ct);
        Flash(T("Page.Removed"));
        return Redirect(At("/share"));
    }

    private async Task LoadAsync(bool values)
    {
        if (Fresh)
        {
            Choices = [.. (await access.ChoicesAsync(Person, WorkspaceId, Id, Ct)).Select(x => new Choice(x.Key, x.Name, x.IsGroup ? T("Access.Group") : x.Detail))];
            return;
        }

        var row = (await access.ListAsync(Person, WorkspaceId, Id, Ct)).SingleOrDefault(x => x.Id == Number) ?? throw new NotFoundException();
        Name = row.Name;
        if (values)
        {
            (Level, Version) = (row.Level, row.Version);
        }
    }
}
