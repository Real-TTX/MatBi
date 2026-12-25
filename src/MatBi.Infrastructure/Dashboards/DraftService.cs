using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Model;
using MatBi.Infrastructure.Workspaces;

namespace MatBi.Infrastructure.Dashboards;

/// <summary>A measure that is only proposed.</summary>
/// <param name="Id">Its number in the document until it is saved, from <see cref="DraftService.FirstNew"/> on.</param>
public sealed record NewMeasure(long Id, MeasureForm Form)
{
    internal Measure Row(long workspace) => new() { Id = Id, WorkspaceId = workspace, Name = Form.Name!, Kind = Form.Kind, DataTableId = Form.TableId, ColumnId = Form.ColumnId, Format = Form.Format, Decimals = Form.Decimals };
}

/// <summary>Turns a proposal into a dashboard once a person has confirmed it. Before that nothing of it is stored.</summary>
public sealed class DraftService(MatBiDbContext db, WorkspaceService workspaces, ModelService models, DashboardService dashboards)
{
    /// <summary>The numbers of measures that are only proposed. No saved one ever gets so far.</summary>
    public const long FirstNew = 1L << 52;
    private const int MostNumbers = 4;

    /// <summary>Makes the measures somebody has ticked and the dashboard. A tile that needs one of the others is left out.</summary>
    /// <param name="document">Comes back from the browser, so it is checked like any other.</param>
    /// <exception cref="RuleException">Nothing is left of the dashboard, or a measure can no longer be made. Then nothing is stored.</exception>
    public async Task<long> CreateAsync(Person person, long workspace, DashboardForm form, DashboardDocument document, IReadOnlyList<NewMeasure> measures, IReadOnlyCollection<long> ticked, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(measures);
        ArgumentNullException.ThrowIfNull(ticked);
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        document = DashboardRules.Normalise(document);
        var used = document.Measures().ToHashSet();
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        var made = new Dictionary<long, long>();
        foreach (var one in measures.Where(x => x.Id >= FirstNew && ticked.Contains(x.Id) && used.Contains(x.Id)).DistinctBy(x => x.Id).Take(DashboardRules.MostTiles))
        {
            made[one.Id] = (await models.BasicMeasureAsync(person, workspace, one.Form.Kind, one.Form.TableId, one.Form.ColumnId, [one.Form.Name ?? ""], cancel)).Id;
        }

        var pages = document.Pages.Select(x => (Page: x, Left: x.Tiles.Where(y => y.AllMeasures().All(z => z < FirstNew || made.ContainsKey(z))).Select(With).ToList()))
            .Select(x => x.Page with { Tiles = x.Left.Count < x.Page.Tiles.Count ? Place(x.Left) : x.Left }).ToList();
        if (!pages.Exists(x => x.Tiles.Count > 0))
        {
            throw new RuleException("Dashboard.NoTilesLeft");
        }

        var id = await dashboards.CreateAsync(person, workspace, form, document with { Pages = pages }, cancel);
        await transaction.CommitAsync(cancel);
        return id;

        DashboardTile With(DashboardTile tile) => tile with
        {
            Measures = [.. tile.Measures.Select(Number)], Lines = [.. tile.Lines.Select(Number)], TargetMeasure = tile.TargetMeasure is { } target ? Number(target) : null,
            Sort = tile.Sort is { By: ['m', .. var by] } sort && long.TryParse(by, out var old) ? sort with { By = FormattableString.Invariant($"m{Number(old)}") } : tile.Sort,
        };

        long Number(long id) => made.GetValueOrDefault(id, id);
    }

    /// <summary>The key figures side by side on top, then two tiles in a row; a last one that is alone gets the whole width.</summary>
    internal static IReadOnlyList<DashboardTile> Place(IReadOnlyList<DashboardTile> tiles)
    {
        var numbers = tiles.Where(x => x.Kind == TileKind.Number).Take(MostNumbers).ToList();
        var width = DashboardRules.Columns / Math.Max(1, numbers.Count); // no gap beside them, a tile would fall up into it
        var placed = numbers.Select((x, i) => x with { X = i * width, Y = 0, W = width, H = 3 }).ToList();
        var y = 3;
        foreach (var pair in tiles.Where(x => x.Kind != TileKind.Number).Chunk(2))
        {
            var left = pair.Length == 1 ? DashboardRules.Columns : pair[0].Kind == TileKind.Ring && pair[1].Kind != TileKind.Ring ? 4 : pair[1].Kind == TileKind.Ring && pair[0].Kind != TileKind.Ring ? 8 : 6;
            placed.AddRange(pair.Select((x, i) => x with { X = i * left, Y = y, W = i == 0 ? left : DashboardRules.Columns - left, H = 7 }));
            y += 7;
        }

        return placed;
    }
}
