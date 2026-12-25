using MatBi.Core.Accounts;
using MatBi.Infrastructure.Accounts;
using MatBi.Web.Infrastructure;
using MatPlatform;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.SignIn;

/// <summary>Ends the session. Only with a form: a link would let any other site sign people out.</summary>
[OpenToAll]
public sealed class LogoutModel(SessionService sessions, IdentityService identity, MatPlatformSettings platform, SessionCookie cookie) : PortalPage
{
    public IActionResult OnGet() => Redirect("/");

    public async Task<IActionResult> OnPostAsync(string? returnUrl)
    {
        string? token = null;
        if (Visitor.Session is { } session)
        {
            token = platform.IdentityEnabled ? await identity.TokenAsync(session, Ct) : null; // read before the session ends
            await sessions.EndAsync(session.Person, session.Id, Ct);
        }

        cookie.Delete(Response);
        return token is not null && string.IsNullOrEmpty(returnUrl)
            ? MatIdentitySignIn.SignOutAtIdentity(HttpContext, token)
            : Back(returnUrl, platform.IdentityEnabled ? "/login?signedOut=1" : "/login");
    }
}
