using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Accounts;

/// <summary>A line in the list "Where you are signed in".</summary>
public sealed record SessionLine(long Id, DateTime CreatedAt, DateTime LastSeenAt, string? IpAddress, string? UserAgent, bool Current);

/// <summary>
/// Open sessions. The cookie holds a random token, the table its hash: whoever reads the table cannot sign in with it. The person is read anew for each request, so a new
/// role, a closed account or a new password counts at once.
/// </summary>
public sealed class SessionService(MatBiDbContext db, CurrentAccount current, TimeProvider clock)
{
    private static readonly TimeSpan Half = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan Short = TimeSpan.FromHours(12);
    private static readonly TimeSpan Long = TimeSpan.FromDays(30);
    private static readonly TimeSpan Glance = TimeSpan.FromMinutes(5);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>The session behind a cookie, or nothing when it has ended.</summary>
    public async Task<Session?> FindAsync(string? token, CancellationToken cancel = default)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100)
        {
            return null;
        }

        var hash = Secrets.Hash(token);
        var now = Now;
        var row = await db.AccountSessions.AsNoTracking().Include(x => x.Account).SingleOrDefaultAsync(x => x.TokenHash == hash && x.ExpiresAt > now, cancel);
        if (row?.Account is not { Disabled: false } account)
        {
            return null;
        }

        if (!row.NeedsCode)
        {
            current.UserId = account.Id;
            if (now - row.LastSeenAt >= Glance)
            {
                var expires = now + (row.Persistent ? Long : Short);
                await db.AccountSessions.Where(x => x.Id == row.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.LastSeenAt, now).SetProperty(x => x.ExpiresAt, expires), cancel);
            }
        }

        return new Session(row.Id, row.NeedsCode, row.Persistent, new Person(account.Id, account.Name, account.Email, account.Language, account.Role));
    }

    /// <summary>Signs out one session of the person, also on another device.</summary>
    public Task EndAsync(Person person, long session, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        return db.AccountSessions.Where(x => x.Id == session && x.AccountId == person.Id).ExecuteDeleteAsync(cancel);
    }

    /// <summary>Signs out everywhere but here.</summary>
    public Task EndOthersAsync(Session session, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        session.DemandOpen();
        return EndAllAsync(session.Person.Id, session.Id, cancel);
    }

    public async Task<IReadOnlyList<SessionLine>> ListAsync(Session session, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        session.DemandOpen();
        var now = Now;
        return await db.AccountSessions.Where(x => x.AccountId == session.Person.Id && x.ExpiresAt > now && !x.NeedsCode).OrderByDescending(x => x.LastSeenAt)
            .Select(x => new SessionLine(x.Id, x.CreateDate, x.LastSeenAt, x.IpAddress, x.UserAgent, x.Id == session.Id)).ToListAsync(cancel);
    }

    /// <summary>Opens a session for somebody who has shown who they are, and clears away what has ended. The caller saves.</summary>
    internal async Task<string> StartAsync(Account account, bool persistent, bool needsCode, ClientInfo client, CancellationToken cancel, string? identityToken = null, string? identitySession = null)
    {
        var now = Now;
        await db.AccountSessions.Where(x => x.ExpiresAt < now).ExecuteDeleteAsync(cancel);
        var token = Secrets.NewToken();
        db.AccountSessions.Add(new AccountSession
        {
            Account = account,
            TokenHash = Secrets.Hash(token),
            CreateDate = now,
            LastSeenAt = now,
            ExpiresAt = now + (needsCode ? Half : persistent ? Long : Short),
            Persistent = persistent,
            NeedsCode = needsCode,
            IdentityToken = identityToken,
            IdentitySessionId = identitySession,
            IpAddress = client.IpAddress,
            UserAgent = client.UserAgent is { Length: > Limits.UserAgent } agent ? agent[..(Limits.UserAgent - 1)] : client.UserAgent,
        });
        return token;
    }

    /// <summary>The code was right: the session counts in full and gets a new token, so the one from before is worth nothing. The caller saves.</summary>
    internal async Task<string> CompleteAsync(Session session, CancellationToken cancel)
    {
        var row = await db.AccountSessions.SingleOrDefaultAsync(x => x.Id == session.Id, cancel) ?? throw new NotFoundException();
        var token = Secrets.NewToken();
        row.TokenHash = Secrets.Hash(token);
        row.NeedsCode = false;
        row.LastSeenAt = Now;
        row.ExpiresAt = Now + (row.Persistent ? Long : Short);
        return token;
    }

    internal Task EndAllAsync(long account, long? except, CancellationToken cancel) =>
        db.AccountSessions.Where(x => x.AccountId == account && x.Id != except).ExecuteDeleteAsync(cancel);
}
