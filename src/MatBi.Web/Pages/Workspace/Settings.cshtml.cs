using MatBi.Core.Rights;
using MatBi.Infrastructure.Workspaces;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace;

/// <summary>Name, colour and rules of a workspace.</summary>
[NeedsLevel(WorkspaceLevel.Manage)]
public sealed class SettingsModel(WorkspaceService workspaces) : WorkspacePage
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    [BindProperty]
    public string? Colour { get; set; } = "#6d5df6";

    [BindProperty]
    public bool AiSeesValues { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    public void OnGet() => (Name, Description, Colour, AiSeesValues, Version) = (Workspace.Name, Workspace.Description, Workspace.Colour, Workspace.AiSeesValues, Workspace.Version);

    public async Task<IActionResult> OnPostAsync()
    {
        if (await TryAsync(() => workspaces.SaveAsync(Person, Workspace.Id, new WorkspaceForm(Name, Description, Colour, AiSeesValues, Version), Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect(Here("/settings"));
        }

        if (Conflicted)
        {
            OnGet();
        }

        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await workspaces.DeleteAsync(Person, Workspace.Id, Ct);
        Flash(T("Page.Deleted"));
        return Redirect("/workspaces");
    }
}
