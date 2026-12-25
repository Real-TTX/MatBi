using System.Text.RegularExpressions;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Entities;
using MatBi.Core.Enums;
using MatBi.Core.Rights;
using MatBi.Core.Workspaces;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Workspaces;

/// <summary>A workspace as one person sees it, with what they may do there.</summary>
public sealed record WorkspaceView(long Id, string Name, string? Description, string Colour, bool AiSeesValues, WorkspaceLevel Level, uint Version, DateTime ChangedAt);

/// <summary>What the form of a workspace sends.</summary>
public sealed record WorkspaceForm(string? Name, string? Description, string? Colour, bool AiSeesValues, uint Version);

/// <summary>A line of the access list.</summary>
public sealed record AccessLine(long Id, bool IsGroup, string Name, string? Detail, WorkspaceLevel Level, uint Version);

/// <summary>Somebody a workspace can be shared with. <see cref="Key"/> is <c>p12</c> for a person and <c>g3</c> for a group.</summary>
public sealed record AccessChoice(string Key, bool IsGroup, string Name, string? Detail);

/// <summary>
/// Workspaces and who may use them. Everything asks <see cref="LevelsOf"/>: what somebody may not see is not found, and what they may see but not do is forbidden.
/// </summary>
public sealed partial class WorkspaceService(MatBiDbContext db)
{
    /// <summary>The workspaces somebody may see, by name.</summary>
    public async Task<IReadOnlyList<WorkspaceView>> ListAsync(Person person, string? search = null, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        var query = Visible(person);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var like = "%" + search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(x => EF.Functions.ILike(x.Name, like) || EF.Functions.ILike(x.Description!, like));
        }

        return await ViewAsync(person, query, cancel);
    }

    /// <summary>The workspace when the person may see it.</summary>
    /// <exception cref="NotFoundException">It does not exist or is not shared with the person.</exception>
    /// <exception cref="ForbiddenException">The person may see it, but not do this.</exception>
    public async Task<WorkspaceView> OpenAsync(Person person, long id, WorkspaceLevel least = WorkspaceLevel.View, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        var found = (await ViewAsync(person, Visible(person).Where(x => x.Id == id), cancel)).SingleOrDefault() ?? throw new NotFoundException();
        return found.Level >= least ? found : throw new ForbiddenException();
    }

    /// <summary>The workspace, or null when the person has nothing there. For a dashboard that may be shared without it.</summary>
    internal async Task<WorkspaceView?> SeenAsync(Person person, long id, CancellationToken cancel) => (await ViewAsync(person, Visible(person).Where(x => x.Id == id), cancel)).SingleOrDefault();

    /// <summary>Makes a workspace. Whoever makes it manages it.</summary>
    public async Task<long> CreateAsync(Person person, WorkspaceForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        person.Demand(Right.CreateWorkspaces);
        var workspace = new Workspace();
        Fill(workspace, form);
        workspace.Access.Add(new WorkspaceAccess { AccountId = person.Id, Level = WorkspaceLevel.Manage });
        db.Workspaces.Add(workspace);
        await db.SaveChangesAsync(cancel);
        return workspace.Id;
    }

    public async Task SaveAsync(Person person, long id, WorkspaceForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(form);
        await OpenAsync(person, id, WorkspaceLevel.Manage, cancel);
        var workspace = await db.Workspaces.SingleAsync(x => x.Id == id, cancel);
        db.Entry(workspace).Property(x => x.Version).OriginalValue = form.Version;
        Fill(workspace, form);
        await db.SaveAsync(cancel);
    }

    public async Task DeleteAsync(Person person, long id, CancellationToken cancel = default)
    {
        await OpenAsync(person, id, WorkspaceLevel.Manage, cancel);
        var workspace = await db.Workspaces.SingleAsync(x => x.Id == id, cancel);
        workspace.UpdateState = UpdateState.Deleted;
        await db.SaveChangesAsync(cancel);
    }

    /// <summary>Who may use the workspace. Only for those who manage it.</summary>
    public async Task<IReadOnlyList<AccessLine>> AccessAsync(Person person, long id, CancellationToken cancel = default)
    {
        await OpenAsync(person, id, WorkspaceLevel.Manage, cancel);
        return await db.WorkspaceAccess.Where(x => x.WorkspaceId == id).OrderBy(x => x.GroupId == null).ThenBy(x => x.Group!.Name).ThenBy(x => x.Account!.Name)
            .Select(x => new AccessLine(x.Id, x.GroupId != null, x.GroupId != null ? x.Group!.Name : x.Account!.Name, x.GroupId != null ? null : x.Account!.Email, x.Level, x.Version))
            .ToListAsync(cancel);
    }

    /// <summary>People and groups that have no line of their own yet.</summary>
    public async Task<IReadOnlyList<AccessChoice>> ChoicesAsync(Person person, long id, CancellationToken cancel = default)
    {
        await OpenAsync(person, id, WorkspaceLevel.Manage, cancel);
        var there = await db.WorkspaceAccess.Where(x => x.WorkspaceId == id).Select(x => new { x.AccountId, x.GroupId }).ToListAsync(cancel);
        var groups = await db.Groups.OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(cancel);
        var people = await db.Accounts.Where(x => !x.Disabled).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name, x.Email }).ToListAsync(cancel);
        return [.. groups.Where(x => there.All(y => y.GroupId != x.Id)).Select(x => new AccessChoice("g" + x.Id, true, x.Name, null)),
            .. people.Where(x => there.All(y => y.AccountId != x.Id)).Select(x => new AccessChoice("p" + x.Id, false, x.Name, x.Email))];
    }

    /// <summary>Whether values may go to the AI. The caller has checked the access.</summary>
    internal Task<bool> AiSeesValuesAsync(long id, CancellationToken cancel) => db.Workspaces.AnyAsync(x => x.Id == id && x.AiSeesValues, cancel);

    public async Task ShareAsync(Person person, long id, string? who, WorkspaceLevel level, CancellationToken cancel = default)
    {
        var choice = (await ChoicesAsync(person, id, cancel)).SingleOrDefault(x => x.Key == who) ?? throw new RuleException("Rule.Choose", "Who");
        var key = long.Parse(choice.Key[1..], System.Globalization.CultureInfo.InvariantCulture);
        db.WorkspaceAccess.Add(new WorkspaceAccess { WorkspaceId = id, AccountId = choice.IsGroup ? null : key, GroupId = choice.IsGroup ? key : null, Level = Known(level) });
        await db.SaveAsync(cancel);
    }

    public async Task ChangeAccessAsync(Person person, long id, long line, WorkspaceLevel level, uint version, CancellationToken cancel = default)
    {
        var row = await LineAsync(person, id, line, cancel);
        db.Entry(row).Property(x => x.Version).OriginalValue = version;
        row.Level = Known(level);
        await db.SaveAsync(cancel);
    }

    public async Task UnshareAsync(Person person, long id, long line, CancellationToken cancel = default)
    {
        db.WorkspaceAccess.Remove(await LineAsync(person, id, line, cancel));
        await db.SaveAsync(cancel);
    }

    private async Task<WorkspaceAccess> LineAsync(Person person, long id, long line, CancellationToken cancel)
    {
        await OpenAsync(person, id, WorkspaceLevel.Manage, cancel);
        return await db.WorkspaceAccess.SingleOrDefaultAsync(x => x.Id == line && x.WorkspaceId == id, cancel) ?? throw new NotFoundException();
    }

    private static WorkspaceLevel Known(WorkspaceLevel level) => Enum.IsDefined(level) ? level : throw new RuleException("Rule.Choose", "Level");

    /// <summary>The lines that count for the person: the own ones and those of the groups they are in.</summary>
    private IQueryable<WorkspaceAccess> LevelsOf(Person person) =>
        db.WorkspaceAccess.Where(x => x.AccountId == person.Id || x.Group!.Members.Any(m => m.AccountId == person.Id));

    private IQueryable<Workspace> Visible(Person person)
    {
        var lines = LevelsOf(person);
        return person.Role == AppRole.Administrator ? db.Workspaces : db.Workspaces.Where(x => lines.Any(l => l.WorkspaceId == x.Id));
    }

    private async Task<IReadOnlyList<WorkspaceView>> ViewAsync(Person person, IQueryable<Workspace> query, CancellationToken cancel)
    {
        var admin = person.Role == AppRole.Administrator;
        var lines = LevelsOf(person);
        return await query.AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Id).Select(x => new WorkspaceView(x.Id, x.Name, x.Description, x.Colour, x.AiSeesValues,
            admin ? WorkspaceLevel.Manage : lines.Where(l => l.WorkspaceId == x.Id).Max(l => l.Level), x.Version, x.UpdateDate)).ToListAsync(cancel);
    }

    private static void Fill(Workspace workspace, WorkspaceForm form)
    {
        workspace.Name = AccountService.ReadName(form.Name, most: Limits.Name);
        workspace.Description = AccountService.ReadText(form.Description, "Description", Limits.Description);
        workspace.Colour = Colour().IsMatch(form.Colour ?? "") ? form.Colour!.ToLowerInvariant() : throw new RuleException("Rule.Choose", "Colour");
        workspace.AiSeesValues = form.AiSeesValues;
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex Colour();
}
