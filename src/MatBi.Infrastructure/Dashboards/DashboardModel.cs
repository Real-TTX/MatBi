using MatBi.Core;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Model;

namespace MatBi.Infrastructure.Dashboards;

/// <summary>Holds a document against the model of its workspace.</summary>
internal static class DashboardModel
{
    /// <summary>What people see has to be finished. The field of the error is the tile or the filter that is not.</summary>
    public static void Demand(ModelSnapshot model, DashboardDocument document, IReadOnlyCollection<long> images)
    {
        if (!document.Tiles.Any())
        {
            throw new RuleException("Dashboard.NoTiles");
        }

        if (document.Tiles.FirstOrDefault(x => Problem(model, x) is not null || x.Kind == TileKind.Image && !images.Contains(x.Image!.Value)) is { } tile)
        {
            throw new RuleException("Dashboard.Unfinished", tile.Id);
        }

        if (document.Filters.FirstOrDefault(x => !Fits(model, x)) is { } filter)
        {
            throw new RuleException("Dashboard.UnfinishedFilter", filter.Id);
        }
    }

    /// <summary>What a tile still needs, as the key of a sentence. Null when it can be shown.</summary>
    public static string? Problem(ModelSnapshot model, DashboardTile tile)
    {
        var shape = DashboardRules.Shape(tile.Kind);
        if (!shape.Asks)
        {
            return Unfinished(tile);
        }

        if (tile.Measures.Count < shape.LeastMeasures)
        {
            return tile.Kind == TileKind.Scatter ? "Tile.NeedsTwoMeasures" : "Tile.NeedsMeasure";
        }

        if (tile.Rows.Count < shape.LeastRows || tile.Split.Count < shape.LeastSplit)
        {
            return tile.Kind == TileKind.Heat ? "Tile.NeedsTwoDimensions" : "Tile.NeedsDimension";
        }

        return tile.Measures.Count + tile.Rows.Count == 0 ? "Tile.NeedsField"
            : tile.Columns().All(x => IsOpen(model, x)) && tile.AllMeasures().All(x => model.Measures.TryGetValue(x, out var measure) && model.IsOpen(measure)) ? null : "Tile.Gone";
    }

    /// <summary>The same for a tile without numbers.</summary>
    public static string? Unfinished(DashboardTile tile) => tile.Kind == TileKind.Image ? tile.Image is null ? "Tile.NeedsImage" : null : tile.Text is null ? "Tile.NeedsText" : null;

    public static bool Fits(ModelSnapshot model, DashboardFilter filter) => IsOpen(model, filter.Column) && model.Columns[filter.Column].Type is var type && filter.Kind switch
    {
        FilterControl.Period => type is ColumnType.Date or ColumnType.DateTime,
        FilterControl.Range => type is ColumnType.Whole or ColumnType.Decimal,
        _ => true,
    };

    private static bool IsOpen(ModelSnapshot model, long column) => model.Columns.TryGetValue(column, out var found) && model.IsOpen(found);
}
