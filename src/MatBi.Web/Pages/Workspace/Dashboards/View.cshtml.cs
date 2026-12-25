using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Sources;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Dashboards;

/// <summary>A dashboard to look at. The page brings the frame, each tile then loads by itself.</summary>
[NeedsDashboard(WorkspaceLevel.View)]
public sealed class ViewModel(DashboardService dashboards, TileService tiles, DriveService drives, ModelAi ai) : DashboardPageModel
{
    /// <summary>Empty for what is published; those who may edit can look at the draft and at earlier versions.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Version { get; set; }

    [BindProperty(SupportsGet = true, Name = "p")]
    public string? PageId { get; set; }

    /// <summary>Null: there is nothing published yet.</summary>
    public BoardScene? Scene { get; private set; }

    /// <summary>Whether the AI may put the numbers into words here.</summary>
    public bool Words { get; private set; }

    /// <summary>Whether the person has a MatDrive to store files in.</summary>
    public bool Drive { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (Dashboard.Published is not null || !string.IsNullOrEmpty(Version))
        {
            Scene = await SceneAsync(await dashboards.ContentAsync(Person, WorkspaceId, Id, Version, Ct), tiles, PageId, At(), Version, Dashboard.Edits);
            Words = await ai.MaySummariseAsync(WorkspaceId, Ct);
            Drive = await drives.AccountAsync(Person, Ct) is not null;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostFavouriteAsync(bool on, string? back)
    {
        await dashboards.FavouriteAsync(Person, WorkspaceId, Id, on, Ct);
        return Redirect(back == "list" ? List.Url : At() + Request.QueryString.Value?.Replace("?handler=Favourite", "?", StringComparison.Ordinal).Replace("?&", "?", StringComparison.Ordinal).TrimEnd('?'));
    }
}
