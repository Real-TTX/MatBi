using MatBi.Infrastructure.Accounts;
using MatBi.Web.Infrastructure;
using MatPlatform;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatBi.Web.Pages.SignIn;

/// <summary>Signing in with address and password. While nobody is there yet, it leads to the first registration.</summary>
[OpenToAll]
[EnableRateLimiting(RateLimits.SignIn)]
public sealed class LoginModel(AccountService accounts, MatPlatformSettings platform, ILogger<LoginModel> log) : OpenPage
{
    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    [BindProperty]
    public bool Persistent { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (Visitor.Session is not null)
        {
            return Back(ReturnUrl, "/");
        }

        // with MatIdentity the way leads straight there; local=1 opens this form, and after a sign-out or a failure nobody is sent on
        if (platform.IdentityEnabled && !Has("local") && !Has("signedOut") && !Has("ssoError"))
        {
            try
            {
                await HttpContext.ChallengeAsync(MatIdentitySignIn.Scheme, new AuthenticationProperties { RedirectUri = Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : "/" });
                return new EmptyResult();
            }
            catch (InvalidOperationException ex)
            {
                log.LogWarning(ex, "MatIdentity does not answer; the local sign-in is shown.");
                AddError(null, T("Login.Identity.Away"));
            }
        }
        else if (Has("denied") || Has("ssoError"))
        {
            AddError(null, T(Has("unverified") ? "Login.Identity.Unverified" : Has("denied") ? "Login.Identity.Denied" : "Login.Identity.Failed"));
        }

        return !platform.IdentityEnabled && await accounts.IsFreshAsync(Ct) ? Redirect("/register") : Page();
    }

    /// <summary>The address that starts the sign-in through MatIdentity, or null without MatIdentity.</summary>
    public string? IdentityUrl => !platform.IdentityEnabled ? null : string.IsNullOrEmpty(ReturnUrl) ? "/login" : "/login?returnUrl=" + Uri.EscapeDataString(ReturnUrl);

    private bool Has(string name) => Request.Query[name] == "1";

    public async Task<IActionResult> OnPostAsync()
    {
        var pace = StartPace();
        if (await accounts.SignInAsync(Email, Password, Persistent, Client, Ct) is { } token)
        {
            await EnterAsync(token, Persistent);
            return Back(ReturnUrl, "/"); // whether a code comes first, the access filter knows
        }

        await pace.EndAsync(Ct);
        AddError(null, T("Login.Failed"));
        return Page();
    }
}
