using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Instance;
using MatBi.Infrastructure.Mail;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.People;

public sealed record PersonLine(long Id, string Name, string Email, AppRole Role, bool Disabled, bool TwoFactor, DateTime? LastSeenAt);

public sealed record PersonDetail(long Id, string Name, string Email, AppRole Role, bool Disabled, bool TwoFactor, IReadOnlyList<string> Groups, uint Version);

public sealed record PersonForm(string? Name, string? Email, AppRole Role, bool Disabled, uint Version);

public sealed record InvitationLine(long Id, string Email, string Name, AppRole Role, DateTime ExpiresAt);

/// <summary>People and invitations. For administrators, except accepting an invitation.</summary>
/// <param name="Link">The way in. Nobody can read it again later.</param>
/// <param name="Mailed">Whether it is on its way by mail.</param>
public sealed record InvitationSent(string Link, bool Mailed);

public sealed class PeopleService(MatBiDbContext db, SessionService sessions, TwoFactorService twoFactor, InstanceService instance, MailQueue mail, TimeProvider clock)
{
    private static readonly TimeSpan InvitationLasts = TimeSpan.FromDays(7);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<IReadOnlyList<PersonLine>> ListAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        return await db.Accounts.OrderBy(x => x.Name).ThenBy(x => x.Id).Select(x => new PersonLine(x.Id, x.Name, x.Email, x.Role, x.Disabled, x.TwoFactorAt != null,
            db.AccountSessions.Where(s => s.AccountId == x.Id).Max(s => (DateTime?)s.LastSeenAt))).ToListAsync(cancel);
    }

    public async Task<PersonDetail> OpenAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        return await db.Accounts.Where(x => x.Id == id).Select(x => new PersonDetail(x.Id, x.Name, x.Email, x.Role, x.Disabled, x.TwoFactorAt != null,
            x.Groups.Select(g => g.Group!.Name).OrderBy(n => n).ToList(), x.Version)).SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
    }

    public async Task SaveAsync(Person actor, long id, PersonForm form, CancellationToken cancel = default)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(form);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await LockAsync(cancel);
        var account = await db.Accounts.SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw new NotFoundException();
        db.Entry(account).Property(x => x.Version).OriginalValue = form.Version;
        if (id == actor.Id && (form.Disabled || form.Role != account.Role))
        {
            throw new RuleException("Rule.NotYourself", form.Disabled ? "Disabled" : "Role");
        }

        if (account.Role == AppRole.Administrator && (form.Disabled || form.Role != AppRole.Administrator))
        {
            await DemandOtherAdministratorAsync(id, cancel);
        }

        var email = EmailAddress.Read(form.Email);
        account.Name = AccountService.ReadName(form.Name);
        account.Email = email;
        account.EmailKey = EmailAddress.Normalize(email);
        account.Role = Enum.IsDefined(form.Role) ? form.Role : throw new RuleException("Rule.Choose", "Role");
        account.Disabled = form.Disabled;
        try
        {
            await db.SaveAsync(cancel);
        }
        catch (DbUpdateException ex) when (AccountService.IsDuplicate(ex))
        {
            throw new RuleException("Rule.EmailTaken", "Email");
        }

        if (form.Disabled)
        {
            await sessions.EndAllAsync(id, null, cancel);
        }

        await work.CommitAsync(cancel);
    }

    public async Task DeleteAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        if (id == actor.Id)
        {
            throw new RuleException("Rule.NotYourself");
        }

        await using var work = await db.Database.BeginTransactionAsync(cancel);
        await LockAsync(cancel);
        if (await db.Accounts.AnyAsync(x => x.Id == id && x.Role == AppRole.Administrator, cancel))
        {
            await DemandOtherAdministratorAsync(id, cancel);
        }

        await db.Accounts.Where(x => x.Id == id).ExecuteDeleteAsync(cancel);
        await work.CommitAsync(cancel);
    }

    /// <summary>For somebody who has lost the authenticator app and the recovery codes.</summary>
    public async Task ResetTwoFactorAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        await twoFactor.RemoveAsync(await db.Accounts.SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw new NotFoundException(), cancel);
        await sessions.EndAllAsync(id, null, cancel);
    }

    public async Task<IReadOnlyList<InvitationLine>> InvitationsAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        return await db.Invitations.OrderBy(x => x.Name).Select(x => new InvitationLine(x.Id, x.Email, x.Name, x.Role, x.ExpiresAt)).ToListAsync(cancel);
    }

    /// <summary>Invites somebody for seven days. Inviting the same address again makes a new link; the old one no longer works.</summary>
    /// <param name="address">The address of the request, for the link while no public address is set.</param>
    public async Task<InvitationSent> InviteAsync(Person actor, string? name, string? email, AppRole role, string address, CancellationToken cancel = default)
    {
        Check(actor);
        var to = EmailAddress.Read(email);
        var key = EmailAddress.Normalize(to);
        if (await db.Accounts.AnyAsync(x => x.EmailKey == key, cancel))
        {
            throw new RuleException("Rule.EmailTaken", "Email");
        }

        var invitation = await db.Invitations.SingleOrDefaultAsync(x => x.EmailKey == key, cancel);
        if (invitation is null)
        {
            db.Invitations.Add(invitation = new Invitation { EmailKey = key });
        }

        var token = Secrets.NewToken();
        invitation.Name = AccountService.ReadName(name);
        invitation.Email = to;
        invitation.Role = Enum.IsDefined(role) ? role : throw new RuleException("Rule.Choose", "Role");
        invitation.TokenHash = Secrets.Hash(token);
        invitation.ExpiresAt = Now + InvitationLasts;
        var link = $"{await instance.PublicUrlAsync(cancel) ?? address}/invitation/{token}";
        if (mail.CanSend)
        {
            mail.Add(to, actor.Language, "Invitation", link, actor.Name);
        }

        await db.SaveChangesAsync(cancel);
        return new InvitationSent(link, mail.CanSend);
    }

    public Task WithdrawAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        return db.Invitations.Where(x => x.Id == id).ExecuteDeleteAsync(cancel);
    }

    /// <summary>The invitation behind a link, for whoever holds it.</summary>
    public async Task<InvitationLine?> FindInvitationAsync(string? token, CancellationToken cancel = default)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100)
        {
            return null;
        }

        var hash = Secrets.Hash(token);
        var now = Now;
        return await db.Invitations.Where(x => x.TokenHash == hash && x.ExpiresAt > now).Select(x => new InvitationLine(x.Id, x.Email, x.Name, x.Role, x.ExpiresAt)).SingleOrDefaultAsync(cancel);
    }

    /// <summary>Makes the account of an invitation and signs it in. The link works once.</summary>
    public async Task<string> AcceptAsync(string? token, string? name, string? password, string language, ClientInfo client, CancellationToken cancel = default)
    {
        var found = await FindInvitationAsync(token, cancel) ?? throw new NotFoundException();
        var account = AccountService.NewAccount(name, found.Email, password, language, found.Role);
        await using var work = await db.Database.BeginTransactionAsync(cancel);
        if (await db.Invitations.Where(x => x.Id == found.Id).ExecuteDeleteAsync(cancel) == 0)
        {
            throw new NotFoundException();
        }

        db.Accounts.Add(account);
        var session = await sessions.StartAsync(account, false, false, client, cancel);
        try
        {
            await db.SaveChangesAsync(cancel);
        }
        catch (DbUpdateException ex) when (AccountService.IsDuplicate(ex))
        {
            throw new RuleException("Rule.SignInFirst");
        }

        await work.CommitAsync(cancel);
        return session;
    }

    private async Task DemandOtherAdministratorAsync(long id, CancellationToken cancel)
    {
        if (!await db.Accounts.AnyAsync(x => x.Id != id && x.Role == AppRole.Administrator && !x.Disabled, cancel))
        {
            throw new RuleException("Rule.LastAdministrator", "Role");
        }
    }

    /// <summary>One change of the roles at a time, so that two administrators cannot remove each other at the same moment.</summary>
    private Task<int> LockAsync(CancellationToken cancel) => db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(2443)", cancel);

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.ManagePeople);
    }
}
