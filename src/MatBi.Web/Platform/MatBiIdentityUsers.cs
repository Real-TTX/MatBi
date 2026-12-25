using MatBi.Infrastructure.Accounts;
using MatBi.Web.Infrastructure;
using MatPlatform;

namespace MatBi.Web.Platform;

/// <summary>MatBi's side of the sign-in through MatIdentity: the person gets the same session as after a sign-in with a password.</summary>
public sealed class MatBiIdentityUsers(IdentityService identity, SessionService sessions, SessionCookie cookie, Visitor visitor) : IMatIdentityUsers, IMatIdentitySessions
{
    public async Task<MatIdentitySignInResult> SignInAsync(MatIdentityPerson person, HttpContext http, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(http);
        var client = new Core.Accounts.ClientInfo(http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent);
        var (outcome, token) = await identity.SignInAsync(
            new IdentityPerson(person.Subject, person.Email, person.EmailVerified, person.Name ?? person.PreferredUserName, person.Role, person.IdToken, person.SessionId), PageTexts.Language, client, ct);
        if (token is null)
        {
            // the package sends a person whose address is not confirmed to the sign-in page, which says so; a confirmed one is linked above
            return outcome == IdentityOutcome.Unconfirmed ? MatIdentitySignInResult.LinkRequired(person.Subject) : MatIdentitySignInResult.Refused(outcome.ToString());
        }

        if (visitor.Session is { } before)
        {
            await sessions.EndAsync(before.Person, before.Id, ct); // no session stays behind that nobody can end
        }

        cookie.Write(http.Response, token, true);
        return MatIdentitySignInResult.Success();
    }

    public Task EndSessionsAsync(string? subject, string? sessionId, CancellationToken ct) => identity.EndAsync(subject, sessionId, ct);
}
