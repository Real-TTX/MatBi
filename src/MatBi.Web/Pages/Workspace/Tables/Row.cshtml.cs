using System.Globalization;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Tables;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Tables;

/// <summary>One row of an own table.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class RowModel(TableService tables, OwnTableService own) : TablePage(tables, "rows")
{
    /// <summary>The number of the row, or <c>new</c>.</summary>
    [BindProperty(SupportsGet = true)]
    public string Row { get; set; } = "";

    [BindProperty]
    public string? Version { get; set; }

    /// <summary>Saves and opens the next empty row.</summary>
    [BindProperty]
    public bool Next { get; set; }

    public bool Fresh => Row == "new";

    public IReadOnlyList<ColumnView> Columns { get; private set; } = [];

    /// <summary>What the fields show, by the id of the column.</summary>
    public Dictionary<long, string?> Values { get; } = [];

    public IReadOnlyList<Choice> YesNo { get; } = [new("", T("Page.Choose")), new("true", T("Data.Yes")), new("false", T("Data.No"))];

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync(!Fresh);
        return Columns.Count == 0 ? Redirect(At("/columns/new")) : Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var form = await Request.ReadFormAsync(Ct);
        foreach (var column in await Tables.ColumnsAsync(Person, Workspace.Id, TableId, Ct))
        {
            Values[column.Id] = form["v" + column.Id];
        }

        if (await TryAsync(() => own.SaveRowAsync(Person, Workspace.Id, TableId, Known(), Values, PageTexts.Language == Languages.German ? Notation.German : Notation.English, Version, Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect(Next ? At("/rows/new") : At());
        }

        await LoadAsync(Conflicted);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        ModelState.Clear();
        if (await TryAsync(() => own.DeleteRowAsync(Person, Workspace.Id, TableId, Known(), Ct)))
        {
            Flash(T("Page.Deleted"));
            return Redirect(At());
        }

        await LoadAsync(true);
        return Page();
    }

    private long Known() => Fresh ? 0 : long.TryParse(Row, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : throw new NotFoundException();

    private async Task LoadAsync(bool values)
    {
        await OpenAsync();
        Columns = Table.Kind == TableKind.Own ? [.. (await Tables.ColumnsAsync(Person, Workspace.Id, TableId, Ct)).Where(x => !x.Calculated)] : throw new NotFoundException();
        if (!Fresh)
        {
            var row = await own.OpenRowAsync(Person, Workspace.Id, TableId, Known(), Ct);
            if (values)
            {
                Version = row.Version;
                foreach (var column in Columns)
                {
                    Values[column.Id] = Cells.Input(row.Values.GetValueOrDefault(column.Id), column.Notation);
                }
            }
        }
    }
}
