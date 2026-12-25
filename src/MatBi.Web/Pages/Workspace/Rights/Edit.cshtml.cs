using System.Globalization;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Model;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Rights;

/// <summary>One right on rows: who sees the rows where a column has one of these values.</summary>
[NeedsLevel(WorkspaceLevel.Manage)]
public sealed class EditModel(RowRuleService rules, ModelService models) : WorkspacePage
{
    [BindProperty(SupportsGet = true)]
    public string Line { get; set; } = "";

    [BindProperty]
    public string? Who { get; set; }

    [BindProperty]
    public string? ColumnId { get; set; }

    /// <summary>One value in each line.</summary>
    [BindProperty]
    public string? Values { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    public bool Fresh => Line == "new";

    public string Title { get; private set; } = "";

    public IReadOnlyList<Choice> People { get; private set; } = [];

    public IReadOnlyList<Choice> Columns { get; private set; } = [];

    private long Id => long.TryParse(Line, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    public Task OnGetAsync() => LoadAsync(true);

    public async Task<IActionResult> OnPostAsync()
    {
        var form = new RowRuleForm(QueryFields.Number(ColumnId), Who, (Values ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), Version);
        if (await TryAsync(() => rules.SaveAsync(Person, Workspace.Id, Fresh ? 0 : Id == 0 ? throw new NotFoundException() : Id, form, Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect(Here("/rights"));
        }

        await LoadAsync(Conflicted);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await rules.DeleteAsync(Person, Workspace.Id, Id, Ct);
        Flash(T("Page.Deleted"));
        return Redirect(Here("/rights"));
    }

    private async Task LoadAsync(bool values)
    {
        People = [.. (await rules.ChoicesAsync(Person, Workspace.Id, Ct)).Select(x => new Choice(x.Key, x.Name, x.IsGroup ? T("Access.Group") : x.Detail))];
        Columns = QueryFields.Columns(await models.CatalogAsync(Person, Workspace.Id, Ct));
        Title = T("RowRule.New");
        if (Fresh)
        {
            return;
        }

        var row = await rules.OpenAsync(Person, Workspace.Id, Id, Ct);
        Title = $"{row.Who ?? T("RowRule.Gone")}: {row.Table}";
        if (values)
        {
            (Who, ColumnId, Values, Version) = (row.WhoKey, row.ColumnId.ToString(CultureInfo.InvariantCulture), string.Join("\n", row.Values), row.Version);
        }
    }
}
