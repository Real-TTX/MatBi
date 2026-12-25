using System.Globalization;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Model;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Model;

/// <summary>One relationship: which column of many rows points to which key.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
public sealed class EditModel(ModelService models) : WorkspacePage
{
    [BindProperty(SupportsGet = true)]
    public string Line { get; set; } = "";

    [BindProperty]
    public string? FromColumnId { get; set; }

    [BindProperty]
    public string? ToColumnId { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    public bool Fresh => Line == "new";

    public string Title { get; private set; } = "";

    /// <summary>Why it does not work at the moment.</summary>
    public string? Problem { get; private set; }

    public IReadOnlyList<Choice> Columns { get; private set; } = [];

    private long Id => long.TryParse(Line, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    public Task OnGetAsync() => LoadAsync(true);

    public async Task<IActionResult> OnPostAsync()
    {
        var form = new RelationshipForm(QueryFields.Number(FromColumnId), QueryFields.Number(ToColumnId), Version);
        if (await TryAsync(() => models.SaveRelationshipAsync(Person, Workspace.Id, Fresh ? 0 : Id == 0 ? throw new NotFoundException() : Id, form, Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect(Here("/model"));
        }

        await LoadAsync(Conflicted);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await models.DeleteRelationshipAsync(Person, Workspace.Id, Id, Ct);
        Flash(T("Page.Deleted"));
        return Redirect(Here("/model"));
    }

    private async Task LoadAsync(bool values)
    {
        Columns = QueryFields.Columns(await models.CatalogAsync(Person, Workspace.Id, Ct), x => !x.Calculated);
        Title = T("Relationship.New");
        if (Fresh)
        {
            return;
        }

        var row = (await models.RelationshipsAsync(Person, Workspace.Id, Ct)).SingleOrDefault(x => x.Id == Id) ?? throw new NotFoundException();
        Title = $"{row.FromTable} → {row.ToTable}";
        Problem = row.Problem is { } key ? T(key) : null;
        if (values)
        {
            (FromColumnId, ToColumnId, Version) = (row.FromColumnId.ToString(CultureInfo.InvariantCulture), row.ToColumnId.ToString(CultureInfo.InvariantCulture), row.Version);
        }
    }
}
