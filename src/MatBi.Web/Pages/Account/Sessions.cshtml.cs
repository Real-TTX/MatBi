using MatBi.Infrastructure.Accounts;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Account;

/// <summary>Where the person is signed in.</summary>
[SignedIn]
public sealed class SessionsModel(SessionService sessions) : PersonPage
{
    public IReadOnlyList<SessionLine> Lines { get; private set; } = [];

    public async Task OnGetAsync() => Lines = await sessions.ListAsync(Session, Ct);

    public async Task<IActionResult> OnPostEndAsync(long id)
    {
        await sessions.EndAsync(Person, id, Ct);
        return Redirect("/account/sessions");
    }

    public async Task<IActionResult> OnPostEndOthersAsync()
    {
        await sessions.EndOthersAsync(Session, Ct);
        return Redirect("/account/sessions");
    }
}
