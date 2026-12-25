using MatBi.Core.Accounts;
using MatBi.Infrastructure.Accounts;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Pages.SignIn;

/// <summary>
/// A page for somebody who is not signed in yet. What one page knows and the next one needs travels in the encrypted cookie of the messages until somebody is in, never in the
/// address of a page.
/// </summary>
public abstract class OpenPage : PortalPage
{
    /// <summary>The address that was typed last.</summary>
    public string? Typed
    {
        get => TempData.Peek(nameof(Typed)) as string;
        protected set => TempData[nameof(Typed)] = value;
    }

    /// <summary>The field in which the cursor starts: the one with the mistake, else <paramref name="first"/>.</summary>
    public string FocusOn(string first) => ModelState.FirstOrDefault(field => field.Key.Length > 0 && field.Value?.Errors.Count > 0).Key ?? first;

    /// <summary>Somebody is in. Whoever was signed in here before is signed out, so that no session stays behind that nobody can end.</summary>
    protected async Task EnterAsync(string token, bool persistent = false)
    {
        var services = HttpContext.RequestServices;
        if (Visitor.Session is { } before)
        {
            await services.GetRequiredService<SessionService>().EndAsync(before.Person, before.Id, Ct);
        }

        services.GetRequiredService<SessionCookie>().Write(Response, token, persistent);
        TempData.Remove(nameof(Typed));
    }
}
