using System.Globalization;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Tables;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Tables;

/// <summary>Name and type of a column.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class ColumnModel(TableService tables, OwnTableService own) : TablePage(tables, "columns")
{
    /// <summary>The number of the column, or <c>new</c>.</summary>
    [BindProperty(SupportsGet = true)]
    public string Column { get; set; } = "";

    public bool Fresh => Column == "new";

    /// <summary>Own columns and those an import no longer finds.</summary>
    public bool MayDelete { get; private set; }

    [BindProperty]
    public string? Name { get; set; }

    /// <summary>Empty: MatBi finds it out.</summary>
    [BindProperty]
    public string? Type { get; set; }

    [BindProperty]
    public Notation Notation { get; set; }

    [BindProperty]
    public bool Hidden { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    public string Title { get; private set; } = "";

    public IReadOnlyList<Choice> Types => [.. Table.Kind == TableKind.Imported ? new[] { new Choice("", T("Column.Type.Auto")) } : [], .. Enum.GetValues<ColumnType>().Select(x => new Choice(x.ToString(), T("ColumnType." + x)))];

    public IReadOnlyList<Choice> Notations { get; } = [.. Enum.GetValues<Notation>().Select(x => new Choice(x.ToString(), T("Notation." + x)))];

    public Task OnGetAsync() => LoadAsync(true);

    public async Task<IActionResult> OnPostAsync()
    {
        ColumnType? type = Enum.TryParse<ColumnType>(Type, out var known) ? known : null;
        var form = new ColumnForm(Name, type, Notation, Version, Hidden);
        if (await TryAsync(() => Fresh ? own.AddColumnAsync(Person, Workspace.Id, TableId, form, Ct) : Tables.SaveColumnAsync(Person, Workspace.Id, TableId, Known(), form, Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect(At("/columns"));
        }

        await LoadAsync(Conflicted);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        ModelState.Clear();
        if (await TryAsync(() => own.DeleteColumnAsync(Person, Workspace.Id, TableId, Known(), Ct)))
        {
            Flash(T("Page.Deleted"));
            return Redirect(At("/columns"));
        }

        await LoadAsync(true);
        return Page();
    }

    private long Known() => long.TryParse(Column, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : throw new NotFoundException();

    private async Task LoadAsync(bool values)
    {
        await OpenAsync();
        if (Fresh)
        {
            Title = Table.Kind == TableKind.Own ? T("Column.New") : throw new NotFoundException();
            Type ??= nameof(ColumnType.Text);
            return;
        }

        var id = Known();
        var column = (await Tables.ColumnsAsync(Person, Workspace.Id, TableId, Ct)).SingleOrDefault(x => x.Id == id && !x.Calculated) ?? throw new NotFoundException();
        Title = column.Name;
        MayDelete = Table.Kind == TableKind.Own || column.Missing;
        if (values)
        {
            Hidden = column.Hidden;
            (Name, Type, Notation, Version) = (column.Name, column.TypeFixed || Table.Kind != TableKind.Imported ? column.Type.ToString() : "", column.Notation, column.Version);
        }
    }
}
