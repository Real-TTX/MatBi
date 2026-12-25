using MatBi.Infrastructure.Accounts;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Account;

/// <summary>A new password. Every other device is signed out.</summary>
[SignedIn]
public sealed class PasswordModel(AccountService accounts) : PersonPage
{
    [BindProperty]
    public string? Old { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    public bool HasOne { get; private set; }

    public async Task OnGetAsync() => HasOne = await accounts.HasPasswordAsync(Person, Ct);

    public async Task<IActionResult> OnPostAsync()
    {
        if (await TryAsync(() => accounts.ChangePasswordAsync(Session, Old, Password, Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect("/account/password");
        }

        await OnGetAsync();
        return Page();
    }
}
