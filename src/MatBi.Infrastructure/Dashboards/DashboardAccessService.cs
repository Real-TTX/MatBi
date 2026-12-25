using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Dashboards;

/// <summary>Who may see or edit one dashboard besides the people of its workspace. Only for those who manage the workspace.</summary>
public sealed class DashboardAccessService(MatBiDbContext db, DashboardService dashboards)
{
    public async Task<IReadOnlyList<AccessLine>> ListAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        await dashboards.OpenAsync(person, workspace, id, WorkspaceLevel.Manage, cancel);
        return await db.DashboardAccess.Where(x => x.DashboardId == id).OrderBy(x => x.GroupId == null).ThenBy(x => x.Group!.Name).ThenBy(x => x.Account!.Name)
            .Select(x => new AccessLine(x.Id, x.GroupId != null, x.GroupId != null ? x.Group!.Name : x.Account!.Name, x.GroupId != null ? null : x.Account!.Email, x.Level, x.Version)).ToListAsync(cancel);
    }

    /// <summary>People and groups that have no line of their own yet.</summary>
    public async Task<IReadOnlyList<AccessChoice>> ChoicesAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        await dashboards.OpenAsync(person, workspace, id, WorkspaceLevel.Manage, cancel);
        var there = db.DashboardAccess.Where(x => x.DashboardId == id);
        var groups = await db.Groups.Where(x => !there.Any(y => y.GroupId == x.Id)).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(cancel);
        var people = await db.Accounts.Where(x => !x.Disabled && !there.Any(y => y.AccountId == x.Id)).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name, x.Email }).ToListAsync(cancel);
        return [.. groups.Select(x => new AccessChoice("g" + x.Id, true, x.Name, null)), .. people.Select(x => new AccessChoice("p" + x.Id, false, x.Name, x.Email))];
    }

    public async Task ShareAsync(Person person, long workspace, long id, string? who, WorkspaceLevel level, CancellationToken cancel = default)
    {
        var choice = (await ChoicesAsync(person, workspace, id, cancel)).SingleOrDefault(x => x.Key == who) ?? throw new RuleException("Rule.Choose", "Who");
        var key = long.Parse(choice.Key.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture);
        db.DashboardAccess.Add(new DashboardAccess { DashboardId = id, AccountId = choice.IsGroup ? null : key, GroupId = choice.IsGroup ? key : null, Level = Known(level) });
        await db.SaveAsync(cancel);
    }

    public async Task ChangeAsync(Person person, long workspace, long id, long line, WorkspaceLevel level, uint version, CancellationToken cancel = default)
    {
        var row = await LineAsync(person, workspace, id, line, cancel);
        db.Entry(row).Property(x => x.Version).OriginalValue = version;
        row.Level = Known(level);
        await db.SaveAsync(cancel);
    }

    public async Task RemoveAsync(Person person, long workspace, long id, long line, CancellationToken cancel = default)
    {
        db.DashboardAccess.Remove(await LineAsync(person, workspace, id, line, cancel));
        await db.SaveAsync(cancel);
    }

    /// <summary>Whether only the people of the list see the dashboard, or everybody of the workspace too.</summary>
    public async Task LimitAsync(Person person, long workspace, long id, bool limited, CancellationToken cancel = default)
    {
        await dashboards.OpenAsync(person, workspace, id, WorkspaceLevel.Manage, cancel);
        await db.Dashboards.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(y => y.Limited, limited), cancel);
    }

    private async Task<DashboardAccess> LineAsync(Person person, long workspace, long id, long line, CancellationToken cancel)
    {
        await dashboards.OpenAsync(person, workspace, id, WorkspaceLevel.Manage, cancel);
        return await db.DashboardAccess.SingleOrDefaultAsync(x => x.Id == line && x.DashboardId == id, cancel) ?? throw new NotFoundException();
    }

    /// <summary>Managing is a matter of the workspace.</summary>
    private static WorkspaceLevel Known(WorkspaceLevel level) => level is WorkspaceLevel.View or WorkspaceLevel.Edit ? level : throw new RuleException("Rule.Choose", "Level");
}
