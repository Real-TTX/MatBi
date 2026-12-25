using MatBi.Core.Accounts;
using MatBi.Infrastructure.Accounts;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages;

/// <summary>Changes the language: for the browser and, if somebody is signed in, for their account.</summary>
[OpenToAll]
public sealed class LanguageModel(SessionCookie cookie, AccountService accounts) : PortalPage
{
    public IActionResult OnGet() => Redirect("/");

    public async Task<IActionResult> OnPostAsync(string? language, string? returnUrl)
    {
        cookie.WriteLanguage(Response, Languages.Read(language));
        if (Visitor.Session is { NeedsCode: false } session)
        {
            await accounts.SaveLanguageAsync(session, Languages.Read(language), Ct);
        }

        return Back(returnUrl, "/");
    }
}
