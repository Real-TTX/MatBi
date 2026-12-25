using MatBi.Infrastructure.People;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatBi.Web.Pages.SignIn;

/// <summary>Whoever holds the link makes the account it stands for.</summary>
[OpenToAll]
[EnableRateLimiting(RateLimits.SignIn)]
public sealed class InvitationModel(PeopleService people) : OpenPage
{
    [BindProperty(SupportsGet = true)]
    public string? Token { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    public InvitationLine? Found { get; private set; }

    public async Task OnGetAsync()
    {
        Found = await people.FindInvitationAsync(Token, Ct);
        Name = Found?.Name;
    }

    public async Task<IActionResult> OnPostAsync()
    {
        Found = await people.FindInvitationAsync(Token, Ct);
        var token = "";
        if (Found is null || !await TryAsync(async () => token = await people.AcceptAsync(Token, Name, Password, PageTexts.Language, Client, Ct)))
        {
            return Page();
        }

        await EnterAsync(token);
        return Redirect("/");
    }
}
