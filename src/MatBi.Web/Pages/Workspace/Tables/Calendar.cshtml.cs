using MatBi.Core.Rights;
using MatBi.Infrastructure.Tables;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Tables;

/// <summary>A new calendar table with the holidays of a state.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class CalendarModel(OwnTableService tables, TimeProvider time) : WorkspacePage, ICalendarFields
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public int? FromYear { get; set; }

    [BindProperty]
    public int? ToYear { get; set; }

    [BindProperty]
    public string? State { get; set; }

    [BindProperty]
    public string? More { get; set; }

    public void OnGet()
    {
        var year = time.GetUtcNow().Year;
        (Name, FromYear, ToYear, State) = (T("TableKind.Calendar"), year - 5, year + 2, "DE");
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var id = 0L;
        return await TryAsync(async () => id = await tables.SaveCalendarAsync(Person, Workspace.Id, 0, new CalendarForm(Name, null, FromYear, ToYear, State == "DE" ? "" : State, PageTexts.Language, 0, Several(More)), Ct))
            ? Redirect(Here("/tables/" + id))
            : Page();
    }

    /// <summary>A picker sends its choices joined by a comma.</summary>
    internal static IReadOnlyList<string> Several(string? text) => (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
