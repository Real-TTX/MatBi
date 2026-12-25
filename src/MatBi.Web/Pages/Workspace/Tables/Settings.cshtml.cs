using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Tables;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Tables;

/// <summary>Name and description of a table, and deleting it.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class SettingsModel(TableService tables, OwnTableService own) : TablePage(tables, "settings"), ICalendarFields
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    [BindProperty]
    public int? FromYear { get; set; }

    [BindProperty]
    public int? ToYear { get; set; }

    [BindProperty]
    public string? State { get; set; }

    [BindProperty]
    public string? More { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    public async Task OnGetAsync()
    {
        await OpenAsync();
        (Name, Description, Version) = (Table.Name, Table.Description, Table.Version);
        if (Table.Calendar is { } calendar)
        {
            (FromYear, ToYear, State, More) = (calendar.FromYear, calendar.ToYear, calendar.State.Length == 0 ? "DE" : calendar.State, string.Join(',', calendar.Others()));
        }
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await OpenAsync();
        if (await TryAsync(() => Table.Kind == TableKind.Calendar
            ? own.SaveCalendarAsync(Person, Workspace.Id, TableId, new CalendarForm(Name, Description, FromYear, ToYear, State == "DE" ? "" : State, null, Version, CalendarModel.Several(More)), Ct)
            : Tables.SaveAsync(Person, Workspace.Id, TableId, Name, Description, Version, Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect(At());
        }

        return await AgainAsync();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        ModelState.Clear();
        if (await TryAsync(() => Tables.DeleteAsync(Person, Workspace.Id, TableId, Ct)))
        {
            Flash(T("Page.Deleted"));
            return Redirect(Here("/tables"));
        }

        await OnGetAsync();
        return Page();
    }

    private async Task<IActionResult> AgainAsync()
    {
        if (Conflicted)
        {
            await OnGetAsync();
        }
        else
        {
            await OpenAsync();
        }

        return Page();
    }
}
