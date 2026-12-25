using MatBi.Core.Rights;
using MatBi.Infrastructure.Imports;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages.Workspace.Imports;

/// <summary>What is loaded, when, and how it went the last time.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class IndexModel(ImportService imports) : WorkspacePage
{
    public ListView<ImportView> List { get; private set; } = null!;

    public async Task OnGetAsync() => List = new ListView<ImportView>(Request, await imports.ListAsync(Person, Workspace.Id, Ct), x => x.Name, x => $"{x.SourceName} {x.TableName}",
        (T("Import.One"), T("Import.Many"), T("Import.Search")));
}
