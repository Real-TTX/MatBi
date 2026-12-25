using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Ai;

/// <summary>What MatAi may ask in one workspace.</summary>
/// <param name="Values">Whether the AI may see values there. Without that it learns the names and gets no number.</param>
/// <param name="Catalog">The released measures, and the columns to split and filter them by.</param>
public sealed record ToolWorkspace(long Id, string Name, bool Values, Catalog Catalog);

/// <param name="Limited">Rights on rows hold for the person: the numbers are those of their rows.</param>
public sealed record ToolResult(ToolWorkspace Workspace, DataQuery Query, QueryResult Result, bool Limited);

/// <summary>
/// The key figures MatAi's chat and automations may ask for: only measures an editor has released, always with the rights of the person who asks, always calculated by <see cref="QueryService"/>.
/// </summary>
public sealed class ToolService(MatBiDbContext db, WorkspaceService workspaces, ModelService models, QueryService queries)
{
    public const int MostRows = 200;
    public const int UsualRows = 50;

    /// <param name="only">One workspace, or null for all of the person.</param>
    public async Task<IReadOnlyList<ToolWorkspace>> WorkspacesAsync(Person person, long? only, CancellationToken cancel = default)
    {
        var known = await db.Measures.Where(x => x.ForAi && (only == null || x.WorkspaceId == only)).Select(x => x.WorkspaceId).Distinct().ToListAsync(cancel);
        var found = new List<ToolWorkspace>();
        foreach (var one in (await workspaces.ListAsync(person, cancel: cancel)).Where(x => known.Contains(x.Id)))
        {
            var catalog = await models.CatalogAsync(person, one.Id, cancel);
            if (catalog.Measures.Where(x => x.ForAi).ToList() is { Count: > 0 } released)
            {
                found.Add(new ToolWorkspace(one.Id, one.Name, await workspaces.AiSeesValuesAsync(one.Id, cancel), catalog with { Measures = released }));
            }
        }

        return found;
    }

    /// <summary>Calculates what was asked, or says what is wrong with it. Nothing of a query counts as checked because MatAi sent it.</summary>
    public async Task<ToolResult> QueryAsync(Person person, long workspace, DataQuery query, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var place = (await WorkspacesAsync(person, workspace, cancel)).SingleOrDefault() ?? throw new RuleException("Tool.NoWorkspace", null, workspace);
        if (query.Measures.Count == 0)
        {
            throw new RuleException("Tool.NoMeasure");
        }

        if (query.Measures.Where(x => place.Catalog.Measures.All(y => y.Id != x)).ToList() is [var unknown, ..])
        {
            throw new RuleException("Tool.NotReleased", null, unknown); // the same words for one that is not there
        }

        var columns = place.Catalog.Tables.SelectMany(x => x.Columns).Select(x => x.Id).ToHashSet();
        if (query.Dimensions.Select(x => x.Column).Concat(query.Filters.Select(x => x.Column)).Concat(query.Period is { } period ? [period.Column] : []).Where(x => !columns.Contains(x)).ToList() is [var wrong, ..])
        {
            throw new RuleException("Tool.NoColumn", null, wrong);
        }

        if (!place.Values)
        {
            throw new RuleException("Tool.NoValues", null, place.Name);
        }

        var limited = false;
        var asked = query with { Limit = query.Limit is > 0 and <= MostRows ? query.Limit : UsualRows, Total = query.Dimensions.Count > 0 };
        var result = await queries.ReadAsync(person, workspace, x => x.RunAsync(asked, cancel), model =>
        {
            QueryService.Check(model, asked);
            limited = !model.SeesAll && model.Restricted.Count > 0;
        }, cancel);
        return new ToolResult(place, asked, result, limited);
    }
}
