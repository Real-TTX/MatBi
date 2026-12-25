using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Instance;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatBi.Infrastructure.Instance;

/// <summary>The numbers of the installation. Nothing here says who does what.</summary>
public sealed record InstanceNumbers(int People, int Administrators, int Groups, int Workspaces, int Invitations, int MailsWaiting, int MailsFailed, DateTime? LastSeenAt, long DatabaseBytes);

/// <summary>What a broker such as MatOS fixed from outside (<c>MAT_PUBLIC_URL</c>).</summary>
public sealed record InstanceLimits(string? PublicUrl);

/// <summary>
/// The installation as a whole: numbers, the public address, clearing up. The page System asks as a person and has the right checked; the platform interface
/// (<c>/api</c>, its own key) and the housekeeping use the methods that take no person.
/// </summary>
public sealed class InstanceService(MatBiDbContext db, InstanceLimits limits, MailSettings mail, MailQueue mails, MailSender sender, ILogger<InstanceService> log, TimeProvider clock)
{
    public bool PublicUrlFixed => limits.PublicUrl is not null;

    public Task<InstanceNumbers> NumbersAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        return NumbersAsync(cancel);
    }

    /// <summary>Host and name of the database, and the mail server. Only for the page, never for the platform interface.</summary>
    public (string Database, string? MailServer) Places(Person actor)
    {
        Check(actor);
        var at = new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString());
        return ($"PostgreSQL {at.Host}:{at.Port}/{at.Database}", mail.CanSend ? $"{mail.Host}:{mail.Port}" : null);
    }

    /// <summary>Sends a mail to whoever asks, at once, and says what is wrong when it does not go out.</summary>
    public async Task TryMailAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        if (!mail.CanSend)
        {
            throw new RuleException("Report.MailOff");
        }

        try
        {
            await sender.SendAsync(mails.Now(actor.Email, new MailContent(TextCatalog.Get(actor.Language, "Mail.Try.Subject"), TextCatalog.Get(actor.Language, "Mail.Try.Text"), "", "")), cancel);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancel.IsCancellationRequested)
        {
            log.LogWarning("The test mail was not sent: {Message}", ex.Message);
            throw new RuleException("Mail.Try.Failed", null, ex.Message.Length > 200 ? ex.Message[..200] + "…" : ex.Message);
        }
    }

    public Task SavePublicUrlAsync(Person actor, string? url, CancellationToken cancel = default)
    {
        Check(actor);
        return SavePublicUrlAsync(url, cancel);
    }

    /// <summary>Whether dashboards may be shown and sent to people without an account.</summary>
    public Task<bool> AllowLinksAsync(CancellationToken cancel = default) => db.SystemSettings.AnyAsync(x => x.AllowLinks, cancel);

    /// <summary>Allows links without signing in, or stops all of them at once.</summary>
    public async Task SaveLinksAsync(Person actor, bool allow, CancellationToken cancel = default)
    {
        Check(actor);
        (await SettingAsync(cancel)).AllowLinks = allow;
        await db.SaveChangesAsync(cancel);
    }

    /// <summary>Whether a source may lie on this very machine.</summary>
    public Task<bool> AllowLocalAsync(CancellationToken cancel = default) => db.SystemSettings.AnyAsync(x => x.AllowLocal, cancel);

    public async Task SaveLocalAsync(Person actor, bool allow, CancellationToken cancel = default)
    {
        Check(actor);
        (await SettingAsync(cancel)).AllowLocal = allow;
        await db.SaveChangesAsync(cancel);
    }

    public Task<int> CleanUpAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        return CleanUpAsync(cancel);
    }

    public async Task<InstanceNumbers> NumbersAsync(CancellationToken cancel = default) => new(
        await db.Accounts.CountAsync(x => !x.Disabled, cancel),
        await db.Accounts.CountAsync(x => !x.Disabled && x.Role == AppRole.Administrator, cancel),
        await db.Groups.CountAsync(cancel),
        await db.Workspaces.CountAsync(cancel),
        await db.Invitations.CountAsync(cancel),
        await db.OutgoingMails.CountAsync(x => x.Error == null, cancel),
        await db.OutgoingMails.CountAsync(x => x.Error != null, cancel),
        await db.AccountSessions.MaxAsync(x => (DateTime?)x.LastSeenAt, cancel),
        await db.Database.SqlQuery<long>($"select pg_database_size(current_database()) as \"Value\"").SingleAsync(cancel));

    /// <summary>The address for links: fixed from outside, else the stored one, else null (the address of the request).</summary>
    public async Task<string?> PublicUrlAsync(CancellationToken cancel = default) => limits.PublicUrl ?? await db.SystemSettings.Select(x => x.PublicUrl).FirstOrDefaultAsync(cancel);

    public async Task SavePublicUrlAsync(string? url, CancellationToken cancel = default)
    {
        url = url?.Trim().TrimEnd('/');
        if (PublicUrlFixed)
        {
            return;
        }

        if (!string.IsNullOrEmpty(url) && (url.Length > 300 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")))
        {
            throw new RuleException("Rule.Url", "PublicUrl");
        }

        (await SettingAsync(cancel)).PublicUrl = string.IsNullOrEmpty(url) ? null : url;
        await db.SaveChangesAsync(cancel);
    }

    private async Task<SystemSetting> SettingAsync(CancellationToken cancel)
    {
        var row = await db.SystemSettings.FirstOrDefaultAsync(cancel);
        if (row is null)
        {
            db.SystemSettings.Add(row = new SystemSetting());
        }

        return row;
    }

    /// <summary>Removes ended sessions, dead invitations, mails that were given up, pictures no dashboard shows, calls of the AI and runs of imports and reports older than three months, and what alarms did more than a year ago.</summary>
    /// <returns>How many rows went.</returns>
    public async Task<int> CleanUpAsync(CancellationToken cancel = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return await db.AccountSessions.Where(x => x.ExpiresAt < now).ExecuteDeleteAsync(cancel)
            + await db.Invitations.Where(x => x.ExpiresAt < now).ExecuteDeleteAsync(cancel)
            + await db.AiRuns.Where(x => x.StartDate < now.AddMonths(-3)).ExecuteDeleteAsync(cancel)
            + await db.ImportRuns.IgnoreQueryFilters().Where(x => x.StartedAt < now.AddMonths(-3) && x.State != Core.Data.RunState.Running).ExecuteDeleteAsync(cancel)
            + await db.ReportRuns.IgnoreQueryFilters().Where(x => x.StartedAt < now.AddMonths(-3) && x.State != Core.Data.RunState.Running).ExecuteDeleteAsync(cancel)
            + await db.AlarmEvents.IgnoreQueryFilters().Where(x => x.At < now.AddYears(-1)).ExecuteDeleteAsync(cancel)
            + await Dashboards.DashboardService.CleanImagesAsync(db, now.AddDays(-1), cancel)
            + await db.OutgoingMails.Where(x => x.Error != null && x.CreateDate < now.AddDays(-7)).ExecuteDeleteAsync(cancel);
    }

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.SeeSystem);
    }
}

/// <summary>The switch for sources on this machine, for the one place that opens connections. It asks the database each time, so that switching off counts at once.</summary>
internal sealed class LocalSources(IServiceScopeFactory scopes)
{
    public bool Allowed
    {
        get
        {
            using var scope = scopes.CreateScope();
            return scope.ServiceProvider.GetRequiredService<MatBiDbContext>().SystemSettings.Any(x => x.AllowLocal);
        }
    }
}

/// <summary>Clears up every six hours.</summary>
public sealed class HousekeepingWorker(IServiceScopeFactory scopes, ILogger<HousekeepingWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<InstanceService>().CleanUpAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Clearing up failed, it is tried again later.");
            }
        }
    }
}
