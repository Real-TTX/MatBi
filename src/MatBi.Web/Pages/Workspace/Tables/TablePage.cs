using MatBi.Core.Rights;
using MatBi.Infrastructure.Tables;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Tables;

/// <summary>The base of the pages of one table (<c>/w/1/tables/2/…</c>).</summary>
public abstract class TablePage(TableService tables, string tab) : WorkspacePage
{
    /// <summary>The number of the table, from the address.</summary>
    [BindProperty(SupportsGet = true, Name = "table")]
    public long TableId { get; set; }

    public TableView Table { get; private set; } = null!;

    public string Tab { get; } = tab;

    public bool MayEdit => Workspace.Level >= WorkspaceLevel.Edit;

    public string At(string path = "") => Here($"/tables/{TableId}{path}");

    protected TableService Tables { get; } = tables;

    protected async Task OpenAsync() => Table = await Tables.OpenAsync(Person, Workspace.Id, TableId, cancel: Ct);
}
