using MatBi.Infrastructure.Accounts;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatBi.Web.Pages.SignIn;

/// <summary>The second step of the sign-in.</summary>
[HalfSignedIn]
[EnableRateLimiting(RateLimits.SignIn)]
public sealed class CodeModel(TwoFactorService twoFactor, SessionCookie cookie) : OpenPage
{
    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    [BindProperty(SupportsGet = true)]
    public bool Recovery { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var session = Visitor.Session!;
        if (await twoFactor.SignInAsync(session, Code, Recovery, Ct) is not { } token)
        {
            AddError("Code", T(Recovery ? "Code.Recovery.Failed" : "Code.Failed"));
            return Page();
        }

        cookie.Write(Response, token, session.Persistent);
        return Back(ReturnUrl, "/");
    }
}
