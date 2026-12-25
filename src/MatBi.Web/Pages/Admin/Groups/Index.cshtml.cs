using MatBi.Core.Rights;
using MatBi.Infrastructure.People;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages.Admin.Groups;

/// <summary>All groups.</summary>
[Needs(Right.ManageGroups)]
public sealed class IndexModel(GroupService groups) : PersonPage
{
    public ListView<GroupLine> List { get; private set; } = null!;

    public async Task OnGetAsync() => List = new ListView<GroupLine>(Request, await groups.ListAsync(Person, Ct), x => x.Name, x => x.Description,
        (T("Groups.One"), T("Nav.Groups"), T("Groups.Search")));
}
