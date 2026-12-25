using System.Globalization;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Tables;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Tables;

/// <summary>A column that is calculated from the others of its row.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class FormulaModel(TableService tables, OwnTableService own, ModelService models) : TablePage(tables, "columns")
{
    [BindProperty(SupportsGet = true)]
    public string Column { get; set; } = "";

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Formula { get; set; }

    [BindProperty]
    public bool Hidden { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    public bool Fresh => Column == "new";

    public string Title { get; private set; } = "";

    /// <summary>The names a formula can use.</summary>
    public IReadOnlyList<string> Names { get; private set; } = [];

    private long Id => long.TryParse(Column, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : throw new NotFoundException();

    public Task OnGetAsync() => LoadAsync(true);

    public async Task<IActionResult> OnPostAsync()
    {
        if (await TryAsync(() => models.SaveColumnAsync(Person, Workspace.Id, TableId, Fresh ? 0 : Id, new FormulaColumnForm(Name, Formula, Hidden, Version), Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect(At());
        }

        await LoadAsync(Conflicted);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        ModelState.Clear();
        if (await TryAsync(() => own.DeleteColumnAsync(Person, Workspace.Id, TableId, Id, Ct)))
        {
            Flash(T("Page.Deleted"));
            return Redirect(At("/columns"));
        }

        await LoadAsync(true);
        return Page();
    }

    private async Task LoadAsync(bool values)
    {
        await OpenAsync();
        var columns = await Tables.ColumnsAsync(Person, Workspace.Id, TableId, Ct);
        Names = [.. columns.Where(x => Fresh || x.Id != Id).Select(x => $"[{x.Name}]")];
        Title = T("Formula.New");
        if (!Fresh)
        {
            var column = columns.SingleOrDefault(x => x.Id == Id && x.Calculated) ?? throw new NotFoundException();
            Title = column.Name;
            if (values)
            {
                (Name, Formula, Hidden, Version) = (column.Name, column.Formula, column.Hidden, column.Version);
            }
        }
    }
}
