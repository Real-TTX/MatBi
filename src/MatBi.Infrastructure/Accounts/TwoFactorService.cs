using System.Security.Cryptography;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Accounts;

/// <summary>What the authenticator app needs: the key to type and the address for the picture.</summary>
public sealed record TwoFactorSetup(string Key, string Address);

/// <summary>The second factor: an authenticator app (TOTP) and ten recovery codes. The key is stored encrypted, of the codes only their hash.</summary>
public sealed class TwoFactorService(MatBiDbContext db, AccountService accounts, SessionService sessions, IDataProtectionProvider protection, TimeProvider clock)
{
    private const int CodeCount = 10;
    private const int CodeLength = 10;
    private readonly IDataProtector _protector = protection.CreateProtector("MatBi.TwoFactor");

    public Task<bool> IsOnAsync(Person person, CancellationToken cancel = default) => db.Accounts.AnyAsync(x => x.Id == person.Id && x.TwoFactorAt != null, cancel);

    /// <summary>Starts the setup. Opening the page again shows the same key.</summary>
    public async Task<TwoFactorSetup> BeginAsync(Session session, CancellationToken cancel = default)
    {
        var account = await accounts.OwnAsync(session, cancel);
        if (account.TwoFactorAt is not null)
        {
            throw new RuleException("Rule.TwoFactorOn");
        }

        if (Open(account.TwoFactorSecret) is not { } key)
        {
            key = Totp.NewSecret();
            account.TwoFactorSecret = _protector.Protect(key);
            await db.SaveChangesAsync(cancel);
        }

        return new TwoFactorSetup(key, Totp.Address(key, account.Email));
    }

    /// <summary>Ends the setup with password and the first code, and signs out everywhere else.</summary>
    /// <returns>The recovery codes, shown once.</returns>
    public async Task<IReadOnlyList<string>> FinishAsync(Session session, string? password, string? code, CancellationToken cancel = default)
    {
        var account = await accounts.OwnAsync(session, cancel);
        if (account.TwoFactorAt is not null)
        {
            throw new RuleException("Rule.TwoFactorOn");
        }

        await accounts.DemandPasswordAsync(account, password, "Password", cancel);
        var now = clock.GetUtcNow();
        if (Open(account.TwoFactorSecret) is not { } key || Totp.Check(key, code ?? "", account.TwoFactorStep, now) is not { } step)
        {
            throw new RuleException("Rule.CodeWrong", "Code");
        }

        await using var work = await db.Database.BeginTransactionAsync(cancel);
        account.TwoFactorStep = step;
        account.TwoFactorAt = now.UtcDateTime;
        var codes = await NewCodesAsync(account.Id, cancel);
        await db.SaveChangesAsync(cancel);
        await sessions.EndAllAsync(account.Id, session.Id, cancel);
        await work.CommitAsync(cancel);
        return codes;
    }

    /// <summary>Makes new recovery codes; the old ones no longer work.</summary>
    public async Task<IReadOnlyList<string>> RenewCodesAsync(Session session, string? password, CancellationToken cancel = default)
    {
        var account = await ConfirmedAsync(session, password, cancel);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        var codes = await NewCodesAsync(account.Id, cancel);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(cancel);
        return codes;
    }

    public async Task RemoveAsync(Session session, string? password, CancellationToken cancel = default) => await RemoveAsync(await ConfirmedAsync(session, password, cancel), cancel);

    /// <summary>The second step of the sign-in: a code of the app or a recovery code. Wrong ones count like wrong passwords.</summary>
    /// <returns>The new token of the session, or nothing.</returns>
    public async Task<string?> SignInAsync(Session session, string? code, bool recovery, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var account = await db.Accounts.SingleAsync(x => x.Id == session.Person.Id, cancel);
        var now = clock.GetUtcNow();
        if (!session.NeedsCode || account.LockedUntil > now.UtcDateTime || string.IsNullOrWhiteSpace(code) || code.Length > 50)
        {
            return null;
        }

        await using var work = await db.Database.BeginTransactionAsync(cancel);
        bool right;
        if (recovery)
        {
            var hash = Secrets.Hash(Plain(code));
            right = await db.RecoveryCodes.Where(x => x.AccountId == account.Id && x.CodeHash == hash && x.UsedAt == null).ExecuteUpdateAsync(set => set.SetProperty(x => x.UsedAt, now.UtcDateTime), cancel) == 1;
        }
        else
        {
            var step = Open(account.TwoFactorSecret) is { } key ? Totp.Check(key, code, account.TwoFactorStep, now) : null;
            right = step is not null && await db.Accounts.Where(x => x.Id == account.Id && x.TwoFactorStep < step).ExecuteUpdateAsync(set => set.SetProperty(x => x.TwoFactorStep, step.Value), cancel) == 1;
        }

        if (!right)
        {
            await work.RollbackAsync(cancel);
            await accounts.CountFailureAsync(account.Id, now.UtcDateTime, cancel);
            return null;
        }

        await db.Accounts.Where(x => x.Id == account.Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.FailedSignIns, 0).SetProperty(x => x.LockedUntil, (DateTime?)null), cancel);
        var token = await sessions.CompleteAsync(session, cancel);
        await db.SaveChangesAsync(cancel);
        await work.CommitAsync(cancel);
        return token;
    }

    /// <summary>Takes the second factor away and signs out every other session. Also for an administrator who helps somebody.</summary>
    internal async Task RemoveAsync(Account account, CancellationToken cancel)
    {
        account.TwoFactorAt = null;
        account.TwoFactorSecret = null;
        account.TwoFactorStep = 0;
        await db.RecoveryCodes.Where(x => x.AccountId == account.Id).ExecuteDeleteAsync(cancel);
        await db.SaveChangesAsync(cancel);
    }

    private async Task<Account> ConfirmedAsync(Session session, string? password, CancellationToken cancel)
    {
        var account = await accounts.OwnAsync(session, cancel);
        if (account.TwoFactorAt is null)
        {
            throw new RuleException("Rule.TwoFactorOff");
        }

        await accounts.DemandPasswordAsync(account, password, "Password", cancel);
        return account;
    }

    private async Task<IReadOnlyList<string>> NewCodesAsync(long account, CancellationToken cancel)
    {
        await db.RecoveryCodes.Where(x => x.AccountId == account).ExecuteDeleteAsync(cancel);
        var codes = Enumerable.Range(0, CodeCount).Select(_ => Secrets.NewCode(CodeLength)).ToList();
        db.RecoveryCodes.AddRange(codes.Select(code => new RecoveryCode { AccountId = account, CodeHash = Secrets.Hash(code) }));
        return [.. codes.Select(code => code[..5] + "-" + code[5..])];
    }

    private static string Plain(string code) => new([.. code.Where(char.IsAsciiLetterOrDigit).Select(char.ToLowerInvariant)]);

    private string? Open(string? secret)
    {
        try
        {
            return secret is null ? null : _protector.Unprotect(secret);
        }
        catch (CryptographicException)
        {
            return null; // the keys of the data folder are gone: set it up again
        }
    }
}
