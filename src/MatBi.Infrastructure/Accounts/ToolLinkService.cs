using System.Security.Cryptography;
using System.Text;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Accounts;

/// <summary>Who asks through MatAi, as MatAi says it.</summary>
/// <param name="Connection">Names the connection. It changes with its key.</param>
/// <param name="Person">The number of the person in that MatAi. Null: it does not say who asks.</param>
/// <param name="Subject">Their subject at MatIdentity, when MatAi knows it.</param>
public sealed record ToolCaller(string Connection, string? Person, string? Subject);

public enum ToolLinkState
{
    None = 0,

    /// <summary>MatIdentity names the person here. If it does so in MatAi too, nothing is to be done.</summary>
    Identity = 1,

    /// <summary>The person has told MatAi a code.</summary>
    Code = 2,
}

/// <summary>
/// Which person of MatBi asks through MatAi. MatIdentity says it for those who are linked with it here and there. The others show a code here and tell it to MatAi, which proves that both
/// accounts are theirs. An e-mail address proves nothing: in MatAi everybody can change their own.
/// </summary>
public sealed class ToolLinkService(MatBiDbContext db, TimeProvider clock)
{
    private const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // nothing that looks like something else
    private static readonly TimeSpan Valid = TimeSpan.FromMinutes(10);

    /// <summary>Null: nobody here, or an account that is switched off. Then nothing is answered.</summary>
    public async Task<Person?> FindAsync(ToolCaller caller, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var account = caller.Subject is { Length: > 0 } subject ? await db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => x.IdentitySubject == subject, cancel) : null;
        if (account is null && Key(caller) is { } key)
        {
            account = await db.ToolLinks.AsNoTracking().Where(x => x.Person == key).Select(x => x.Account).SingleOrDefaultAsync(cancel);
        }

        return account is { Disabled: false } ? new Person(account.Id, account.Name, account.Email, account.Language, account.Role) : null;
    }

    /// <param name="connection">The connection of today. A link of an earlier one does not count.</param>
    public async Task<(ToolLinkState State, DateTime? Since)> StateAsync(Person person, string connection, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        var link = await db.ToolLinks.AsNoTracking().FirstOrDefaultAsync(x => x.AccountId == person.Id, cancel);
        return link?.Person?.StartsWith(connection + ":", StringComparison.Ordinal) == true ? (ToolLinkState.Code, link.Since)
            : (await db.Accounts.AnyAsync(x => x.Id == person.Id && x.IdentitySubject != null, cancel) ? ToolLinkState.Identity : ToolLinkState.None, null);
    }

    /// <summary>A code that holds for ten minutes and once. Only its hash is kept.</summary>
    public async Task<string> CodeAsync(Person person, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        var code = RandomNumberGenerator.GetString(Letters, 8);
        var link = await db.ToolLinks.FirstOrDefaultAsync(x => x.AccountId == person.Id, cancel);
        if (link is null)
        {
            db.ToolLinks.Add(link = new ToolLink { AccountId = person.Id });
        }

        (link.CodeHash, link.CodeUntil) = (Hash(code), clock.GetUtcNow().UtcDateTime + Valid);
        await db.SaveAsync(cancel);
        return $"{code[..4]}-{code[4..]}";
    }

    /// <summary>MatAi passes on a code: from now on its person is the one who made it.</summary>
    public async Task<Person> ConnectAsync(ToolCaller caller, string? code, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var (key, hash, now) = (Key(caller) ?? throw new RuleException("Tool.Nobody"), Hash(new string([.. (code ?? "").ToUpperInvariant().Where(char.IsAsciiLetterOrDigit)])), clock.GetUtcNow().UtcDateTime);
        var link = await db.ToolLinks.Include(x => x.Account).SingleOrDefaultAsync(x => x.CodeHash == hash && x.CodeUntil > now && !x.Account!.Disabled, cancel) ?? throw new RuleException("Tool.WrongCode");
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        await db.ToolLinks.Where(x => x.Person == key && x.AccountId != link.AccountId).ExecuteUpdateAsync(x => x.SetProperty(y => y.Person, (string?)null).SetProperty(y => y.Since, (DateTime?)null), cancel);
        (link.Person, link.Since, link.CodeHash, link.CodeUntil) = (key, now, null, null);
        await db.SaveAsync(cancel);
        await transaction.CommitAsync(cancel);
        return new Person(link.Account!.Id, link.Account.Name, link.Account.Email, link.Account.Language, link.Account.Role);
    }

    public Task EndAsync(Person person, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        return db.ToolLinks.Where(x => x.AccountId == person.Id).ExecuteDeleteAsync(cancel);
    }

    private static string? Key(ToolCaller caller) => caller.Person is { Length: > 0 and <= 64 } person ? $"{caller.Connection}:{person}" : null;

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
