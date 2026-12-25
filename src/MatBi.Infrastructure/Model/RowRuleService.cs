using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Data;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Model;

/// <param name="Who">Null when the person or the group no longer exists. The rule stays, so that the table does not open.</param>
/// <param name="WhoKey">As in <see cref="AccessChoice"/>.</param>
/// <param name="Reaches">The other tables the rule counts for.</param>
public sealed record RowRuleView(long Id, long TableId, string Table, long ColumnId, string Column, ColumnType Type, bool IsGroup, string? Who, string? WhoKey, IReadOnlyList<string> Values, IReadOnlyList<string> Reaches, uint Version);

public sealed record RowRuleForm(long ColumnId, string? Who, IReadOnlyList<string> Values, uint Version);

/// <summary>Who may see which rows. Only for those who manage the workspace. How the rules work says <see cref="RowRights"/>.</summary>
public sealed class RowRuleService(MatBiDbContext db, WorkspaceService workspaces)
{
    public async Task<IReadOnlyList<RowRuleView>> ListAsync(Person person, long workspace, CancellationToken cancel = default)
    {
        var model = await ModelAsync(person, workspace, cancel);
        var rules = await db.RowRules.AsNoTracking().Where(x => x.DataTable!.WorkspaceId == workspace)
            .Select(x => new { Rule = x, Person = x.Account!.Name, Group = x.Group!.Name }).ToListAsync(cancel);
        return [.. rules.Select(x => new RowRuleView(x.Rule.Id, x.Rule.DataTableId, model.Tables[x.Rule.DataTableId].Name, x.Rule.ColumnId, model.Columns[x.Rule.ColumnId].Name, model.Columns[x.Rule.ColumnId].Type,
                x.Rule.GroupId is not null, x.Rule.GroupId is not null ? x.Group : x.Person, x.Rule.GroupId is { } group ? $"g{group}" : x.Rule.AccountId is { } account ? $"p{account}" : null, x.Rule.Values,
                [.. model.Tables.Values.Where(y => y.Id != x.Rule.DataTableId && model.RulesReaching(y.Id).Contains(x.Rule.DataTableId)).Select(y => y.Name).Order(StringComparer.CurrentCultureIgnoreCase)], x.Rule.Version))
            .OrderBy(x => x.Table, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Who, StringComparer.CurrentCultureIgnoreCase)];
    }

    public async Task<RowRuleView> OpenAsync(Person person, long workspace, long id, CancellationToken cancel = default) =>
        (await ListAsync(person, workspace, cancel)).SingleOrDefault(x => x.Id == id) ?? throw new NotFoundException();

    /// <summary>The people and groups the workspace or one of its dashboards is shared with, with the people in those groups.</summary>
    public async Task<IReadOnlyList<AccessChoice>> ChoicesAsync(Person person, long workspace, CancellationToken cancel = default)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Manage, cancel);
        var access = db.WorkspaceAccess.Where(x => x.WorkspaceId == workspace).Select(x => new { x.AccountId, x.GroupId }).Union(db.DashboardAccess.Where(x => x.Dashboard!.WorkspaceId == workspace).Select(x => new { x.AccountId, x.GroupId }));
        var groups = await db.Groups.Where(x => access.Any(y => y.GroupId == x.Id)).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(cancel);
        var people = await db.Accounts.Where(x => access.Any(y => y.AccountId == x.Id || db.GroupMembers.Any(z => z.GroupId == y.GroupId && z.AccountId == x.Id))).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name, x.Email }).ToListAsync(cancel);
        return [.. groups.Select(x => new AccessChoice("g" + x.Id, true, x.Name, null)), .. people.Select(x => new AccessChoice("p" + x.Id, false, x.Name, x.Email))];
    }

    /// <param name="id">0 for a new one.</param>
    public async Task<long> SaveAsync(Person person, long workspace, long id, RowRuleForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(form);
        var model = await ModelAsync(person, workspace, cancel);
        var column = model.Columns.GetValueOrDefault(form.ColumnId) ?? throw new RuleException("Rule.Choose", "ColumnId");
        var who = (await ChoicesAsync(person, workspace, cancel)).SingleOrDefault(x => x.Key == form.Who) ?? throw new RuleException("Rule.Choose", "Who");
        var values = form.Values.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => column.Type == ColumnType.Text ? x : x.Trim()).Distinct().ToList();
        if (values.Count is 0 or > 500)
        {
            throw new RuleException(values.Count == 0 ? "Rule.Values" : "Query.TooMuch", "Values");
        }

        var type = new FormulaSql(model, new Arguments()).Column(column, "f").Type;
        try
        {
            QueryValues.Read(values, type);
        }
        catch (RuleException ex)
        {
            throw new RuleException(ex.Key, "Values", [.. ex.Values]);
        }

        var row = id == 0 ? new RowRule() : await db.RowRules.SingleOrDefaultAsync(x => x.Id == id && x.DataTable!.WorkspaceId == workspace, cancel) ?? throw new NotFoundException();
        if (id == 0)
        {
            db.RowRules.Add(row);
        }
        else
        {
            db.Entry(row).Property(x => x.Version).OriginalValue = form.Version;
        }

        var key = long.Parse(who.Key.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture);
        (row.DataTableId, row.ColumnId, row.AccountId, row.GroupId, row.Values) = (column.DataTableId, column.Id, who.IsGroup ? null : key, who.IsGroup ? key : null, values);
        await db.SaveAsync(cancel);
        return row.Id;
    }

    /// <summary>Deletes a rule. With the last one of a table everybody sees its rows again.</summary>
    public async Task DeleteAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Manage, cancel);
        if (await db.RowRules.Where(x => x.Id == id && x.DataTable!.WorkspaceId == workspace).ExecuteDeleteAsync(cancel) == 0)
        {
            throw new NotFoundException();
        }
    }

    private async Task<ModelSnapshot> ModelAsync(Person person, long workspace, CancellationToken cancel)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Manage, cancel);
        return await ModelSnapshot.LoadAsync(db, workspace, person, WorkspaceLevel.Manage, cancel);
    }
}
