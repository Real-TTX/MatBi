using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Imports;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Imports;

/// <summary>How an import is doing: start it, stop it, look at the last runs.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class ViewModel(ImportService imports, MatBi.Infrastructure.Ai.ModelAi ai) : WorkspacePage
{
    /// <summary>After an import the AI can say which column has the wrong type.</summary>
    public bool MayCheck { get; private set; }

    public ImportView Import { get; private set; } = null!;

    public IReadOnlyList<RunView> Runs { get; private set; } = [];

    public Task OnGetAsync(long import) => LoadAsync(import);

    public async Task<IActionResult> OnPostStartAsync(long import)
    {
        if (await TryAsync(() => imports.StartAsync(Person, Workspace.Id, import, Ct)))
        {
            return Redirect(Here("/imports/" + import));
        }

        await LoadAsync(import);
        return Page();
    }

    public async Task<IActionResult> OnPostCancelAsync(long import)
    {
        await imports.CancelAsync(Person, Workspace.Id, import, Ct);
        return Redirect(Here("/imports/" + import));
    }

    private async Task LoadAsync(long import)
    {
        Import = await imports.OpenAsync(Person, Workspace.Id, import, Ct);
        Runs = await imports.RunsAsync(Person, Workspace.Id, import, cancel: Ct);
        MayCheck = Import.Last?.State == RunState.Done && await ai.IsAvailableAsync(Ct);
    }
}
