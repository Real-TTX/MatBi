using MatBi.Infrastructure.Dashboards;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MatBi.Web.Pages.Links;

/// <summary>
/// A dashboard behind a link, or the question for its password. The form carries no token: in a frame of another site there is no cookie to compare it with, and the password it asks for is
/// all it needs.
/// </summary>
[NeedsLink(locked: true)]
[IgnoreAntiforgeryToken]
[EnableRateLimiting(RateLimits.SignIn)]
public sealed class IndexModel(LinkService links, TileService tiles) : BoardPage
{
    [BindProperty(SupportsGet = true)]
    public string Token { get; set; } = "";

    [BindProperty(SupportsGet = true, Name = "p")]
    public string? PageId { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    /// <summary>Null: the password is still missing.</summary>
    public BoardScene? Scene { get; private set; }

    /// <summary>Whether a site shows the page in a frame. Then the head is as small as it gets.</summary>
    public bool Framed => Request.Headers["Sec-Fetch-Dest"] == "iframe";

    public async Task OnGetAsync()
    {
        if (Visitor.Link!.Content is { } content)
        {
            Scene = await SceneAsync(content, tiles, PageId, "/s/" + Uri.EscapeDataString(Token), null, false);
        }
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (await links.UnlockAsync(Token, Password, Ct) is { } proof)
        {
            LinkCookie.Write(Response, Token, proof);
            return Redirect("/s/" + Uri.EscapeDataString(Token));
        }

        AddError(nameof(Password), T("Link.Wrong"));
        return Page();
    }
}
