using MatBi.Infrastructure.Model;

namespace MatBi.Web.Infrastructure;

/// <summary>Where the boxes and lines of the model stand: each table right of all tables that point to it.</summary>
public sealed class ModelDrawing
{
    public const int BoxWidth = 170;
    public const int BoxHeight = 40;
    private const int StepX = 270;
    private const int StepY = 64;

    public ModelDrawing(IReadOnlyList<RelationshipView> relationships)
    {
        ArgumentNullException.ThrowIfNull(relationships);
        var names = relationships.SelectMany(x => new[] { (x.FromTableId, x.FromTable), (x.ToTableId, x.ToTable) }).Distinct().OrderBy(x => x.Item2, StringComparer.CurrentCultureIgnoreCase).ToList();
        var depth = names.ToDictionary(x => x.Item1, _ => 0);
        for (var round = 0; round < names.Count; round++) // there are no circles, so this many rounds are enough
        {
            foreach (var x in relationships)
            {
                depth[x.ToTableId] = Math.Max(depth[x.ToTableId], depth[x.FromTableId] + 1);
            }
        }

        var columns = names.GroupBy(x => depth[x.Item1]).ToDictionary(x => x.Key, x => x.ToList());
        var most = columns.Count == 0 ? 0 : columns.Values.Max(x => x.Count);
        Boxes = [.. names.Select(x => new Box(x.Item1, x.Item2.Length > 20 ? x.Item2[..19] + "…" : x.Item2, 1 + depth[x.Item1] * StepX, 1 + (most - columns[depth[x.Item1]].Count) * StepY / 2 + columns[depth[x.Item1]].IndexOf(x) * StepY))];
        var places = Boxes.ToDictionary(x => x.Id);
        Lines = [.. relationships.Select(x => new Line(places[x.FromTableId].X + BoxWidth, places[x.FromTableId].Y + BoxHeight / 2, places[x.ToTableId].X, places[x.ToTableId].Y + BoxHeight / 2, x.Problem is not null))];
        (Width, Height) = (2 + (columns.Count - 1) * StepX + BoxWidth, 2 + (most - 1) * StepY + BoxHeight);
    }

    public sealed record Box(long Id, string Name, int X, int Y);

    public sealed record Line(int X1, int Y1, int X2, int Y2, bool Broken)
    {
        public string Path => FormattableString.Invariant($"M{X1} {Y1}C{X1 + 50} {Y1} {X2 - 50} {Y2} {X2} {Y2}");
    }

    public IReadOnlyList<Box> Boxes { get; }

    public IReadOnlyList<Line> Lines { get; }

    public int Width { get; }

    public int Height { get; }
}
