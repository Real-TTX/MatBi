using System.Globalization;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Reports;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Reports;

/// <summary>Somebody a mail goes to.</summary>
/// <param name="Person">With whose rights the numbers are read. Null: somebody without an account, who has none.</param>
public sealed record Reader(Person? Person, string Name, string Email, string Language);

/// <summary>Finds the people behind a list of recipients, and who can be on one.</summary>
public sealed class AudienceService(MatBiDbContext db)
{
    /// <summary>The people and groups the workspace is shared with, the people in these groups, and those who have only this dashboard. Whoever has no access would get nothing.</summary>
    /// <param name="dashboard">Null: only those of the workspace.</param>
    internal async Task<IReadOnlyList<AccessChoice>> ChoicesAsync(Person person, long workspace, long? dashboard, CancellationToken cancel)
    {
        var limited = dashboard is not null && await db.Dashboards.AnyAsync(x => x.Id == dashboard && x.Limited, cancel);
        var places = db.WorkspaceAccess.Where(x => x.WorkspaceId == workspace && (!limited || x.Level == WorkspaceLevel.Manage));
        var lines = db.DashboardAccess.Where(x => x.DashboardId == dashboard);
        var groups = await db.Groups.Where(x => places.Any(y => y.GroupId == x.Id) || lines.Any(y => y.GroupId == x.Id)).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(cancel);
        var there = groups.Select(x => x.Id).ToList();
        var people = await db.Accounts.Where(x => !x.Disabled && (x.Id == person.Id || places.Any(y => y.AccountId == x.Id) || lines.Any(y => y.AccountId == x.Id) || db.GroupMembers.Any(y => y.AccountId == x.Id && there.Contains(y.GroupId))))
            .OrderBy(x => x.Name).Select(x => new { x.Id, x.Name, x.Email }).ToListAsync(cancel);
        return [.. groups.Select(x => new AccessChoice("g" + x.Id, true, x.Name, null)), .. people.Select(x => new AccessChoice("p" + x.Id, false, x.Name, x.Email))];
    }

    /// <summary>The names of a list, for those who edit it.</summary>
    internal async Task<IReadOnlyList<AccessChoice>> NamesAsync(Audience audience, CancellationToken cancel)
    {
        var groups = await db.Groups.Where(x => audience.Groups.Contains(x.Id)).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(cancel);
        var people = await db.Accounts.Where(x => audience.People.Contains(x.Id)).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name, x.Email }).ToListAsync(cancel);
        return [.. groups.Select(x => new AccessChoice("g" + x.Id, true, x.Name, null)), .. people.Select(x => new AccessChoice("p" + x.Id, false, x.Name, x.Email))];
    }

    /// <summary>The list as it may be stored. Who stands on it already may stay.</summary>
    /// <param name="who">Keys of <see cref="AccessChoice"/>.</param>
    /// <exception cref="RuleException">Somebody is not to choose from.</exception>
    internal async Task<Audience> CheckAsync(Person person, long workspace, long? dashboard, IReadOnlyList<string> who, Audience before, CancellationToken cancel)
    {
        var known = (await ChoicesAsync(person, workspace, dashboard, cancel)).Select(x => x.Key).Concat(before.People.Select(x => "p" + x)).Concat(before.Groups.Select(x => "g" + x)).ToHashSet();
        return who.All(known.Contains) ? new Audience(Ids('p'), Ids('g'), []) : throw new RuleException("Rule.Choose", "Who");

        IReadOnlyList<long> Ids(char kind) => [.. who.Where(x => x[0] == kind).Select(x => long.Parse(x.AsSpan(1), CultureInfo.InvariantCulture)).Distinct().Order()];
    }

    /// <summary>Everybody on the list, once. An address that belongs to an account counts as this account, also when it is locked.</summary>
    /// <param name="language">For those without an account.</param>
    internal async Task<IReadOnlyList<Reader>> ReadersAsync(Audience audience, string language, CancellationToken cancel)
    {
        var keys = audience.Addresses.Select(EmailAddress.Normalize).ToList();
        var accounts = await db.Accounts.AsNoTracking()
            .Where(x => audience.People.Contains(x.Id) || keys.Contains(x.EmailKey) || db.GroupMembers.Any(y => y.AccountId == x.Id && audience.Groups.Contains(y.GroupId)))
            .OrderBy(x => x.Name).ThenBy(x => x.Id).ToListAsync(cancel);
        var known = accounts.Select(x => x.EmailKey).ToHashSet();
        return [.. accounts.Where(x => !x.Disabled).Select(Of), .. audience.Addresses.Where(x => !known.Contains(EmailAddress.Normalize(x))).Select(x => new Reader(null, x, x, language))];
    }

    internal async Task<Reader?> ReaderAsync(long account, CancellationToken cancel) =>
        await db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == account && !x.Disabled, cancel) is { } found ? Of(found) : null;

    private static Reader Of(Account x) => new(new Person(x.Id, x.Name, x.Email, x.Language, x.Role), x.Name, x.Email, x.Language);
}
