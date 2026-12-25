using MatBi.Core.Rights;
using MatBi.Infrastructure.Workspaces;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspaces;

/// <summary>Makes a workspace.</summary>
[Needs(Right.CreateWorkspaces)]
public sealed class NewModel(WorkspaceService workspaces) : PersonPage
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    [BindProperty]
    public string? Colour { get; set; } = "#6d5df6";

    [BindProperty]
    public bool AiSeesValues { get; set; }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        long id = 0;
        return await TryAsync(async () => id = await workspaces.CreateAsync(Person, new WorkspaceForm(Name, Description, Colour, AiSeesValues, 0), Ct)) ? Redirect("/w/" + id) : Page();
    }
}
