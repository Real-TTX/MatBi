using MatBi.Infrastructure.Accounts;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Account;

/// <summary>The own name and language.</summary>
[SignedIn]
public sealed class IndexModel(AccountService accounts, SessionCookie cookie) : PersonPage
{
    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Language { get; set; }

    public IReadOnlyList<Choice> LanguageChoices { get; } = [.. Languages.All.Select(x => new Choice(x, Languages.Name(x)))];

    public void OnGet() => (Name, Language) = (Person.Name, Person.Language);

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await TryAsync(() => accounts.SaveProfileAsync(Session, Name, Language, Ct)))
        {
            return Page();
        }

        cookie.WriteLanguage(Response, Languages.Read(Language));
        Flash(TextCatalog.Get(Languages.Read(Language), "Page.Saved"));
        return Redirect("/account");
    }
}
