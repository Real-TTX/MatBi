using MatBi.Core.Rights;
using MatBi.Infrastructure.People;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;

namespace MatBi.Web.Pages.Admin.Groups;

/// <summary>Makes a group (<c>/admin/groups/new</c>) or changes one with its members.</summary>
[Needs(Right.ManageGroups)]
public sealed class EditModel(GroupService groups, PeopleService people) : PersonPage
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    /// <summary>The ids of the people, joined by a comma: that is how the picker shows and posts several choices.</summary>
    [BindProperty]
    public string? Members { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    [BindProperty(SupportsGet = true)]
    public string Group { get; set; } = "";

    public bool Fresh => Group == "new";

    public string Title { get; private set; } = "";

    public IReadOnlyList<Choice> People { get; private set; } = [];

    private long Id => Fresh ? 0 : long.TryParse(Group, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : throw new NotFoundException();

    public Task OnGetAsync() => LoadAsync(true);

    public async Task<IActionResult> OnPostAsync()
    {
        if (await TryAsync(() => groups.SaveAsync(Person, Id, new GroupForm(Name, Description, Chosen(Members), Version), Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect("/admin/groups");
        }

        await LoadAsync(Conflicted);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await groups.DeleteAsync(Person, Id, Ct);
        Flash(T("Page.Deleted"));
        return Redirect("/admin/groups");
    }

    private static List<long> Chosen(string? ids) =>
        [.. (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => long.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0).Where(x => x > 0)];

    private async Task LoadAsync(bool values)
    {
        People = [.. (await people.ListAsync(Person, Ct)).Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), x.Name, x.Email))];
        if (Fresh)
        {
            return;
        }

        var group = await groups.OpenAsync(Person, Id, Ct);
        Title = group.Name;
        if (values)
        {
            (Name, Description, Members, Version) = (group.Name, group.Description, string.Join(',', group.Members), group.Version);
        }
    }
}
