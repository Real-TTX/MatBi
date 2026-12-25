using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Sources;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages.Workspace.Sources;

/// <summary>Where the data comes from.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class IndexModel(DataSourceService sources) : WorkspacePage
{
    public ListView<SourceView> List { get; private set; } = null!;

    public async Task OnGetAsync() => List = new ListView<SourceView>(Request, await sources.ListAsync(Person, Workspace.Id, Ct), x => x.Name, Place, (T("Source.One"), T("Source.Many"), T("Source.Search")));

    internal static string Place(SourceView source) => source.Kind switch
    {
        SourceKind.File or SourceKind.Drive => source.Settings.FileName ?? "–",
        SourceKind.Web or SourceKind.App => Uri.TryCreate(source.Settings.Url, UriKind.Absolute, out var url) ? url.Host : "–",
        _ => $"{source.Settings.Host} / {source.Settings.Database}",
    };
}
