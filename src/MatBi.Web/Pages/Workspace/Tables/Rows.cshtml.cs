using System.Globalization;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Tables;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages.Workspace.Tables;

/// <summary>The rows of a table, sorted by any column.</summary>
[NeedsLevel(WorkspaceLevel.View)]
public sealed class RowsModel(TableService tables, ModelAi ai) : TablePage(tables, "rows")
{
    public RowPage Data { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public long? Sort { get; private set; }

    public bool Descending { get; private set; }

    /// <summary>Whether the AI can draft a dashboard from this table.</summary>
    public bool Drafts { get; private set; }

    public async Task OnGetAsync()
    {
        await OpenAsync();
        Sort = long.TryParse(ListQuery.Text(Request, "sort"), NumberStyles.None, CultureInfo.InvariantCulture, out var sort) ? sort : null;
        Descending = Request.Query["dir"] == "desc";
        Data = await Tables.RowsAsync(Person, Workspace.Id, TableId, ListQuery.Page(Request), Sort, Descending, Ct);
        Drafts = Data.Total > 0 && Table.Kind != TableKind.Calendar && Workspace.Level >= WorkspaceLevel.Edit && await ai.IsAvailableAsync(Ct);
        Pager = new PagerModel { Page = Data.Page, PageSize = TableService.PageSize, Total = (int)Math.Min(int.MaxValue, Data.Total), Url = page => Link(page, Sort, Descending) };
    }

    public string Link(int page, long? sort, bool descending) => At($"?page={page}" + (sort is null ? "" : $"&sort={sort}&dir={(descending ? "desc" : "asc")}"));
}
