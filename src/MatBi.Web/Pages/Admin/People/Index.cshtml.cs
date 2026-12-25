using MatBi.Core.Rights;
using MatBi.Infrastructure.People;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Admin.People;

/// <summary>Everybody with an account, and the open invitations.</summary>
[Needs(Right.ManagePeople)]
public sealed class IndexModel(PeopleService people) : PersonPage
{
    public ListView<PersonLine> List { get; private set; } = null!;

    public IReadOnlyList<InvitationLine> Invitations { get; private set; } = [];

    public async Task OnGetAsync()
    {
        List = new ListView<PersonLine>(Request, await people.ListAsync(Person, Ct), x => x.Name, x => x.Email, (T("People.One"), T("Nav.People"), T("People.Search")));
        Invitations = await people.InvitationsAsync(Person, Ct);
    }

    public async Task<IActionResult> OnPostWithdrawAsync(long id)
    {
        await people.WithdrawAsync(Person, id, Ct);
        Flash(T("Page.Deleted"));
        return Redirect("/admin/people");
    }
}
