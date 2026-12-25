using MatBi.Core.Rights;
using MatBi.Infrastructure.Workspaces;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;

namespace MatBi.Web.Pages.Workspace.Access;

/// <summary>Shares the workspace (<c>/access/new</c>) or changes what somebody may do.</summary>
[NeedsLevel(WorkspaceLevel.Manage)]
public sealed class EditModel(WorkspaceService workspaces) : WorkspacePage
{
    [BindProperty]
    public string? Who { get; set; }

    [BindProperty]
    public WorkspaceLevel Level { get; set; } = WorkspaceLevel.View;

    [BindProperty]
    public uint Version { get; set; }

    [BindProperty(SupportsGet = true)]
    public string Line { get; set; } = "";

    public bool Fresh => Line == "new";

    public string Name { get; private set; } = "";

    public IReadOnlyList<Choice> Choices { get; private set; } = [];

    public IReadOnlyList<Choice> Levels { get; } = [.. Enum.GetValues<WorkspaceLevel>().Select(x => new Choice(x.ToString(), T("Level." + x), T("Level." + x + ".Text")))];

    private long Id => long.TryParse(Line, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    public async Task OnGetAsync() => await LoadAsync(true);

    public async Task<IActionResult> OnPostAsync()
    {
        var done = await TryAsync(() => Fresh
            ? workspaces.ShareAsync(Person, Workspace.Id, Who, Level, Ct)
            : workspaces.ChangeAccessAsync(Person, Workspace.Id, Id, Level, Version, Ct));
        if (done)
        {
            Flash(T("Page.Saved"));
            return Redirect(Here("/access"));
        }

        await LoadAsync(Conflicted);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await workspaces.UnshareAsync(Person, Workspace.Id, Id, Ct);
        Flash(T("Page.Removed"));
        return Redirect(Here("/access"));
    }

    private async Task LoadAsync(bool values)
    {
        if (Fresh)
        {
            Choices = [.. (await workspaces.ChoicesAsync(Person, Workspace.Id, Ct)).Select(x => new Choice(x.Key, x.Name, x.IsGroup ? T("Access.Group") : x.Detail))];
            return;
        }

        var row = (await workspaces.AccessAsync(Person, Workspace.Id, Ct)).SingleOrDefault(x => x.Id == Id) ?? throw new NotFoundException();
        Name = row.Name;
        if (values)
        {
            (Level, Version) = (row.Level, row.Version);
        }
    }
}
