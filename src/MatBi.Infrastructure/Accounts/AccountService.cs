using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBi.Infrastructure.Accounts;

/// <summary>The own account: registering the first person, signing in, profile and password.</summary>
public sealed class AccountService(MatBiDbContext db, SessionService sessions, TimeProvider clock)
{
    private const int FreeTries = 5;
    private static readonly Passwords Hasher = new();

    /// <summary>The address of the administrator an install without a person makes.</summary>
    public const string SeededAddress = "admin@matbi.local";

    /// <summary>Whether nobody is there yet: then the first person registers and becomes the administrator.</summary>
    public async Task<bool> IsFreshAsync(CancellationToken cancel = default) => !await db.Accounts.AnyAsync(cancel);

    /// <summary>Makes the first account, an administrator, and signs it in. Afterwards registering is closed.</summary>
    /// <returns>The token of the session.</returns>
    public async Task<string> RegisterFirstAsync(string? name, string? email, string? password, string language, ClientInfo client, CancellationToken cancel = default)
    {
        var account = NewAccount(name, email, password, language, AppRole.Administrator);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(2442)", cancel); // two people at the same moment: only one is the first
        if (!await IsFreshAsync(cancel))
        {
            throw new ForbiddenException();
        }

        db.Accounts.Add(account);
        var token = await sessions.StartAsync(account, false, false, client, cancel);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(cancel);
        return token;
    }

    /// <summary>
    /// Makes the administrator of an install without a person (MatOS sets a generated password), so that no stranger can be the first to register. Only while nobody is there: the password
    /// of an account is never changed from here.
    /// </summary>
    /// <returns>Whether it was made.</returns>
    public async Task<bool> SeedAsync(string? password, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(password) || !await IsFreshAsync(cancel))
        {
            return false;
        }

        var account = NewAccount("Administrator", SeededAddress, password, Languages.Read(null), AppRole.Administrator);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(2442)", cancel);
        if (!await IsFreshAsync(cancel))
        {
            return false;
        }

        db.Accounts.Add(account);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(cancel);
        return true;
    }

    /// <summary>Signs in with address and password.</summary>
    /// <returns>The token of the session, or nothing. Why it failed is not said: wrong address, wrong password, closed or locked for a moment.</returns>
    public async Task<string?> SignInAsync(string? email, string? password, bool persistent, ClientInfo client, CancellationToken cancel = default)
    {
        var key = EmailAddress.Normalize(email ?? "");
        var account = await db.Accounts.SingleOrDefaultAsync(x => x.EmailKey == key, cancel);
        var now = clock.GetUtcNow().UtcDateTime;
        if (account?.PasswordHash is null || account.Disabled || account.LockedUntil > now || password is not { Length: > 0 and <= Limits.Password })
        {
            Hasher.CheckNobody(password is { Length: <= Limits.Password } ? password : "");
            return null;
        }

        if (!Hasher.Check(account.PasswordHash, password))
        {
            await CountFailureAsync(account.Id, now, cancel);
            return null;
        }

        account.FailedSignIns = 0;
        account.LockedUntil = null;
        var token = await sessions.StartAsync(account, persistent, account.TwoFactorAt is not null, client, cancel);
        await db.SaveChangesAsync(cancel);
        return token;
    }

    /// <summary>Changes name and language.</summary>
    public async Task SaveProfileAsync(Session session, string? name, string? language, CancellationToken cancel = default)
    {
        var account = await OwnAsync(session, cancel);
        account.Name = ReadName(name);
        account.Language = Languages.Read(language);
        await db.SaveChangesAsync(cancel);
    }

    public async Task SaveLanguageAsync(Session session, string language, CancellationToken cancel = default)
    {
        (await OwnAsync(session, cancel)).Language = Languages.Read(language);
        await db.SaveChangesAsync(cancel);
    }

    /// <summary>Changes the password and signs out everywhere else. Whoever has none yet (MatIdentity) sets the first one.</summary>
    public async Task ChangePasswordAsync(Session session, string? old, string? password, CancellationToken cancel = default)
    {
        var account = await OwnAsync(session, cancel);
        await DemandPasswordAsync(account, old, "Old", cancel);
        Passwords.Demand(password, account.Email);
        account.PasswordHash = Hasher.Hash(password!);
        await db.SaveChangesAsync(cancel);
        await sessions.EndAllAsync(account.Id, session.Id, cancel);
    }

    public Task<bool> HasPasswordAsync(Person person, CancellationToken cancel = default) => db.Accounts.AnyAsync(x => x.Id == person.Id && x.PasswordHash != null, cancel);

    internal async Task<Account> OwnAsync(Session session, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(session);
        session.DemandOpen();
        return await db.Accounts.SingleOrDefaultAsync(x => x.Id == session.Person.Id, cancel) ?? throw new NotFoundException();
    }

    /// <summary>Asks for the password once more, with the same limit of tries as the sign-in.</summary>
    internal async Task DemandPasswordAsync(Account account, string? password, string field, CancellationToken cancel)
    {
        if (account.PasswordHash is null)
        {
            return;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        if (account.LockedUntil > now)
        {
            throw new RuleException("Rule.Wait", field);
        }

        if (password is not { Length: > 0 and <= Limits.Password } || !Hasher.Check(account.PasswordHash, password))
        {
            await CountFailureAsync(account.Id, now, cancel);
            throw new RuleException("Rule.PasswordWrong", field);
        }
    }

    /// <summary>After five wrong tries the next one waits a minute, then two, four … up to an hour.</summary>
    internal static TimeSpan? WaitAfter(int failed) => failed < FreeTries ? null : TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, Math.Min(failed - FreeTries, 10))));

    internal async Task CountFailureAsync(long account, DateTime now, CancellationToken cancel)
    {
        await db.Accounts.Where(x => x.Id == account).ExecuteUpdateAsync(set => set.SetProperty(x => x.FailedSignIns, x => x.FailedSignIns + 1), cancel);
        var failed = await db.Accounts.Where(x => x.Id == account).Select(x => x.FailedSignIns).SingleAsync(cancel);
        if (WaitAfter(failed) is { } wait)
        {
            var until = now + wait;
            await db.Accounts.Where(x => x.Id == account).ExecuteUpdateAsync(set => set.SetProperty(x => x.LockedUntil, until), cancel);
        }
    }

    internal static Account NewAccount(string? name, string? email, string? password, string language, AppRole role)
    {
        var address = EmailAddress.Read(email);
        var account = new Account { Name = ReadName(name), Email = address, EmailKey = EmailAddress.Normalize(address), Language = Languages.Read(language), Role = role };
        Passwords.Demand(password, address);
        account.PasswordHash = Hasher.Hash(password!);
        return account;
    }

    internal static string ReadName(string? name, string field = "Name", int most = Limits.PersonName)
    {
        name = name?.Trim();
        return string.IsNullOrEmpty(name) ? throw new RuleException("Rule.Name", field) : name.Length > most ? throw new RuleException("Rule.TooLong", field, most) : name;
    }

    internal static string? ReadText(string? text, string field, int most)
    {
        text = text?.Trim();
        return string.IsNullOrEmpty(text) ? null : text.Length > most ? throw new RuleException("Rule.TooLong", field, most) : text;
    }

    internal static bool IsDuplicate(DbUpdateException ex) => ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
