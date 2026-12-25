using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.People;

public sealed record GroupLine(long Id, string Name, string? Description, int People);

public sealed record GroupDetail(long Id, string Name, string? Description, IReadOnlyList<long> Members, uint Version);

public sealed record GroupForm(string? Name, string? Description, IReadOnlyList<long> Members, uint Version);

/// <summary>Groups of people. For administrators.</summary>
public sealed class GroupService(MatBiDbContext db)
{
    public async Task<IReadOnlyList<GroupLine>> ListAsync(Person actor, CancellationToken cancel = default)
    {
        Check(actor);
        return await db.Groups.OrderBy(x => x.Name).Select(x => new GroupLine(x.Id, x.Name, x.Description, x.Members.Count)).ToListAsync(cancel);
    }

    public async Task<GroupDetail> OpenAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        return await db.Groups.Where(x => x.Id == id).Select(x => new GroupDetail(x.Id, x.Name, x.Description, x.Members.Select(m => m.AccountId).ToList(), x.Version))
            .SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
    }

    /// <summary>Makes a group (<paramref name="id"/> 0) or changes one, with its members.</summary>
    public async Task<long> SaveAsync(Person actor, long id, GroupForm form, CancellationToken cancel = default)
    {
        Check(actor);
        ArgumentNullException.ThrowIfNull(form);
        Group group;
        if (id == 0)
        {
            db.Groups.Add(group = new Group());
        }
        else
        {
            group = await db.Groups.Include(x => x.Members).SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw new NotFoundException();
            db.Entry(group).Property(x => x.Version).OriginalValue = form.Version;
            db.Entry(group).Property(x => x.Name).IsModified = true; // a change of the members alone counts as a change of the group
        }

        group.Name = AccountService.ReadName(form.Name, most: Limits.Name);
        group.Description = AccountService.ReadText(form.Description, "Description", Limits.Description);
        var wanted = await db.Accounts.Where(x => form.Members.Contains(x.Id)).Select(x => x.Id).ToListAsync(cancel);
        foreach (var gone in group.Members.Where(x => !wanted.Contains(x.AccountId)).ToList())
        {
            group.Members.Remove(gone);
        }

        foreach (var added in wanted.Where(x => group.Members.All(m => m.AccountId != x)))
        {
            group.Members.Add(new GroupMember { AccountId = added });
        }

        try
        {
            await db.SaveAsync(cancel);
        }
        catch (DbUpdateException ex) when (AccountService.IsDuplicate(ex))
        {
            throw new RuleException("Rule.GroupName", "Name");
        }

        return group.Id;
    }

    public async Task DeleteAsync(Person actor, long id, CancellationToken cancel = default)
    {
        Check(actor);
        await db.Groups.Where(x => x.Id == id).ExecuteDeleteAsync(cancel);
    }

    private static void Check(Person actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        actor.Demand(Right.ManageGroups);
    }
}
