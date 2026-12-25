using MatBi.Core.Rights;
using MatBi.Infrastructure.Imports;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Tables;

/// <summary>The short way: choose a file, and it is a table.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
[RequestSizeLimit(Limits.Upload + (1 << 20))]
[RequestFormLimits(MultipartBodyLengthLimit = Limits.Upload + (1 << 20))]
public sealed class FileModel(ImportService imports) : WorkspacePage
{
    [BindProperty(Name = "File")]
    public IFormFile? Upload { get; set; }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await using var file = Upload?.OpenReadStream();
        var import = 0L;
        if (!await TryAsync(async () => import = await imports.FromFileAsync(Person, Workspace.Id, Upload?.FileName ?? "", file, Ct)))
        {
            return Page();
        }

        return Redirect(Here("/tables/" + (await imports.OpenAsync(Person, Workspace.Id, import, Ct)).TableId));
    }
}
