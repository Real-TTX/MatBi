using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatBi.Infrastructure.Accounts;

/// <summary>Somebody whom MatIdentity has signed in.</summary>
/// <param name="EmailConfirmed">Whether MatIdentity knows that the address belongs to the person.</param>
/// <param name="Role">The role MatIdentity gives in MatBi, or null when MatBi decides.</param>
public sealed record IdentityPerson(string Subject, string? Email, bool EmailConfirmed, string? Name, string? Role, string? IdToken, string? SessionId);

public enum IdentityOutcome
{
    SignedIn,
    Closed,

    /// <summary>MatIdentity sent no address, so there is nothing to make an account from.</summary>
    NoAddress,

    /// <summary>There is an account with this address, and MatIdentity has not confirmed that the address belongs to the person.</summary>
    Unconfirmed,

    /// <summary>The account of this address belongs to another person of MatIdentity.</summary>
    OtherPerson,
}

/// <summary>
/// The sign-in through MatIdentity. An account is found by the <c>sub</c>, else by an address that MatIdentity has confirmed; otherwise a new one is made. An address
/// that is not confirmed opens no account that is there already and uses no invitation, because anybody could claim it. A new account it does get: without a mail server
/// MatIdentity cannot confirm an address, and who may sign in here is decided there.
/// </summary>
public sealed class IdentityService(MatBiDbContext db, SessionService sessions, ILogger<IdentityService> log)
{
    public async Task<(IdentityOutcome Outcome, string? Token)> SignInAsync(IdentityPerson person, string language, ClientInfo client, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentException.ThrowIfNullOrWhiteSpace(person.Subject);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(2442)", cancel); // the same lock as the first registration
        var account = await db.Accounts.SingleOrDefaultAsync(x => x.IdentitySubject == person.Subject, cancel);
        if (account is null)
        {
            if (!EmailAddress.TryRead(person.Email, out var email))
            {
                return (IdentityOutcome.NoAddress, null);
            }

            var key = EmailAddress.Normalize(email);
            account = await db.Accounts.SingleOrDefaultAsync(x => x.EmailKey == key, cancel);
            if (account is null)
            {
                var invited = person.EmailConfirmed ? await db.Invitations.SingleOrDefaultAsync(x => x.EmailKey == key, cancel) : null;
                var name = string.IsNullOrWhiteSpace(person.Name) ? email.Split('@')[0] : person.Name.Trim();
                account = new Account
                {
                    Email = email,
                    EmailKey = key,
                    Name = name[..Math.Min(name.Length, Limits.PersonName)],
                    Language = Languages.Read(language),
                    // the first person is the administrator, unless MatIdentity says who is what
                    Role = string.IsNullOrWhiteSpace(person.Role) && !await db.Accounts.AnyAsync(cancel) ? AppRole.Administrator : invited?.Role ?? AppRole.Member,
                };
                db.Accounts.Add(account);
                if (invited is not null)
                {
                    db.Invitations.Remove(invited);
                }
            }
            else if (account.IdentitySubject is not null)
            {
                return (IdentityOutcome.OtherPerson, null);
            }
            else if (!person.EmailConfirmed)
            {
                return (IdentityOutcome.Unconfirmed, null);
            }

            account.IdentitySubject = person.Subject;
        }

        if (account.Disabled)
        {
            return (IdentityOutcome.Closed, null);
        }

        await FollowRoleAsync(account, person.Role, cancel);
        var token = await sessions.StartAsync(account, true, false, client, cancel, person.IdToken, person.SessionId);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(cancel);
        return (IdentityOutcome.SignedIn, token);
    }

    /// <summary>MatIdentity has signed somebody out: one session, or all of the person.</summary>
    public Task<int> EndAsync(string? subject, string? sessionId, CancellationToken cancel = default) => sessionId is not null
        ? db.AccountSessions.Where(x => x.IdentitySessionId == sessionId).ExecuteDeleteAsync(cancel)
        : db.AccountSessions.Where(x => subject != null && x.Account!.IdentitySubject == subject).ExecuteDeleteAsync(cancel);

    /// <summary>The token MatIdentity needs to end its own session. Null after a sign-in with a password.</summary>
    public Task<string?> TokenAsync(Session session, CancellationToken cancel = default) => db.AccountSessions.Where(x => x.Id == session.Id).Select(x => x.IdentityToken).SingleOrDefaultAsync(cancel);

    private async Task FollowRoleAsync(Account account, string? claim, CancellationToken cancel)
    {
        AppRole? wanted = claim?.Trim().ToLowerInvariant() switch { "admin" => AppRole.Administrator, "creator" => AppRole.Creator, "member" => AppRole.Member, _ => null };
        if (wanted is not { } role || role == account.Role)
        {
            return;
        }

        if (account.Role == AppRole.Administrator && !await db.Accounts.AnyAsync(x => x.Id != account.Id && x.Role == AppRole.Administrator && !x.Disabled, cancel))
        {
            log.LogWarning("MatIdentity takes the role from the last administrator {Id}; it stays.", account.Id);
            return;
        }

        account.Role = role;
    }
}
