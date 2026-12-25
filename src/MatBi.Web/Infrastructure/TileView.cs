using System.Globalization;
using System.Text.Json;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Dashboards;

namespace MatBi.Web.Infrastructure;

/// <summary>Where a tile stands: what its links and pictures need.</summary>
/// <param name="Address">Of the page with the data of the dashboard.</param>
/// <param name="Version">As in the address, empty for the published one.</param>
/// <param name="Edits">In the editor nothing can be clicked.</param>
public sealed record TilePlace(string Address, string? Version, bool Edits = false)
{
    /// <summary>Whether the rows behind a number may be looked at.</summary>
    public bool Rows { get; init; } = true;

    /// <summary>Whether the numbers may be taken away as a file. Not through a link.</summary>
    public bool Files { get; init; }
}

/// <summary>A tile whose numbers have come, or the reason why they have not.</summary>
/// <param name="data">Null when there is only a problem.</param>
public sealed class TileView(DashboardTile tile, BoardNames names, TilePlace place, TileData? data, string? problem = null)
{
    /// <summary>The steps of the colour in a heat map.</summary>
    private const int Heats = 7;

    public DashboardTile Tile => tile;

    public TilePlace Place => place;

    public string? Problem => problem;

    public TileData Data => data ?? throw new InvalidOperationException("There is only a problem.");

    public string? Title { get; } = BoardTexts.Title(tile, names, data?.Path.Count ?? 0);

    public string Name => Title ?? BoardTexts.Kind(tile.Kind);

    /// <summary>What stands small below the title: a period that only this tile has.</summary>
    public string? Sub => tile.Period is { } period ? BoardTexts.Period(period) : null;

    /// <summary>Whether the picture can also be shown as a table.</summary>
    public bool HasPicture => tile.Kind is TileKind.Bar or TileKind.Line or TileKind.Combo or TileKind.Ring or TileKind.Scatter;

    public QueryResult Result => Data.Result ?? throw new InvalidOperationException("This tile has another kind of result.");

    public PivotData Pivot => Data.Pivot ?? throw new InvalidOperationException("This tile has another kind of result.");

    public bool IsEmpty => Data.Pivot is { } pivot ? pivot.Lines.Count == 0 : Data.Result is { } result && (result.Rows.Count == 0 && Data.Page == 1 || result.Measures.Count > 0 && result.Rows.All(x => x.Values.All(y => y is null)));

    /// <summary>The way down, each step with the text of its value.</summary>
    public IReadOnlyList<string> Path => [.. Data.Path.Select(x => BoardTexts.Point(x, names))];

    public static string Text(ResultMeasure measure, object? value) => Cells.Number(measure, value);

    /// <summary>A value of the only measure.</summary>
    public string TextOf(object? value) => Cells.Number(Measure, value);

    /// <summary>The class for the size of the number: a long one gets smaller letters, so that no digit is cut off in a narrow tile.</summary>
    public string NumberSize => SizeOf(TextOf(Value));

    /// <summary>Counts how many letter heights the text is wide; the steps belong to the sizes in board.css.</summary>
    public static string SizeOf(string text) => text.Sum(x => char.IsDigit(x) ? 0.58 : char.IsWhiteSpace(x) || x is '.' or ',' or '\'' or '’' or ':' ? 0.3 : 0.7) switch
    {
        <= 5.4 => "",
        <= 6.3 => "is-long",
        <= 7.7 => "is-longer",
        <= 10.2 => "is-wide",
        _ => "is-wider",
    };

    /// <summary>A share without places: 82 %.</summary>
    public static string Share(decimal share) => Cells.Number(new ResultMeasure(0, "", NumberFormat.Percent, 0, null), share);

    public string Key(ResultRow row, int dimension) => row.IsRest(dimension) ? T("Tile.Rest") : Cells.Key(row.Keys[dimension], Result.Dimensions[dimension].Grain);

    // ---- a key figure

    public object? Value => Result.Rows[0].Values[0];

    public ResultMeasure Measure => Result.Measures[0];

    public object? Before => Data.Compare == Compare.None ? null : Result.Rows[0].Compared[0];

    /// <summary>1 for more, -1 for less, 0 for the same. Null when there is nothing to compare.</summary>
    public int? Direction => Value is decimal now && Before is decimal before ? DirectionOf(now, before, Measure.Format == NumberFormat.Percent) : null;

    /// <summary>A change that would be written as 0 is none.</summary>
    /// <param name="share">Whether the numbers are shares, which change by points.</param>
    public static int DirectionOf(decimal now, decimal before, bool share)
    {
        var shown = share ? (now - before) * 100 : before != 0 ? (now - before) / Math.Abs(before) * 100 : now;
        return share || before != 0 ? Math.Sign(Math.Round(shown, 1, MidpointRounding.AwayFromZero)) : Math.Sign(shown);
    }

    /// <summary>By how much, in words. A share changes by points, everything else in percent.</summary>
    public string? Change
    {
        get
        {
            if (Value is not decimal now || Before is not decimal before || Direction is not { } direction)
            {
                return null;
            }

            if (direction == 0)
            {
                return T("Tile.Change.Same");
            }

            var word = direction > 0 ? "Tile.Change.More" : "Tile.Change.Less";
            return Measure.Format == NumberFormat.Percent ? T(word + ".Points", Cells.Plain(Math.Abs(now - before) * 100, 1))
                : before != 0 ? T(word, Cells.Plain(Math.Abs((now - before) / before) * 100, 1)) : T(word + ".Amount", Text(Measure, Math.Abs(now - before)));
        }
    }

    /// <summary>ok, bad or nothing, when the maker has said what is wanted.</summary>
    public string Tone => tile.Wanted == Wanted.None || Direction is null or 0 ? "" : Direction > 0 == (tile.Wanted == Wanted.More) ? "is-good" : "is-bad";

    /// <summary>The small line as a path in a field of 100 by 30.</summary>
    public (string Line, string Area, string Ends)? Trend
    {
        get
        {
            var values = Data.Trend?.Rows.Where(x => x.Keys[0] is not null).Select(x => x.Values[0] as decimal? ?? 0).ToList();
            if (values is null || values.Count < 3)
            {
                return null;
            }

            var (least, most) = (Math.Min(0, values.Min()), values.Max());
            var height = most == least ? 1 : most - least;
            var points = values.Select((x, i) => $"{Place(100m * i / (values.Count - 1))} {Place(28 - 26 * (x - least) / height)}").ToList();
            var line = "M" + string.Join("L", points);
            var steps = Data.Trend!.Rows.Where(x => x.Keys[0] is not null).ToList();
            return (line, line + "V30H0Z", $"{Cells.Key(steps[0].Keys[0], tile.Trend!.Grain)} – {Cells.Key(steps[^1].Keys[0], tile.Trend.Grain)}");

            static string Place(decimal x) => x.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }

    // ---- a gauge

    /// <summary>How far the target is reached, 1 for all of it.</summary>
    public decimal? Reached => Value is decimal now && Data.Target is { } target && target != 0 ? now / target : null;

    /// <summary>The number stands inside of the arc, so a long one is smaller.</summary>
    public string GaugeSize => Math.Min(19, 128.0 / Math.Max(1, TextOf(Value).Length)).ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>The length of the arc in hundredths. Its end is a little behind the target, or at the value when that is larger.</summary>
    public (string Value, string Target)? Arc
    {
        get
        {
            if (Reached is not { } reached)
            {
                return null;
            }

            var whole = Math.Max(1.25m, reached);
            return ((100 * Math.Clamp(reached, 0, whole) / whole).ToString("0.##", CultureInfo.InvariantCulture), (180 / whole).ToString("0.##", CultureInfo.InvariantCulture));
        }
    }

    // ---- charts

    /// <summary>The first number of the offers that belongs to the colours.</summary>
    private int SplitIndex => tile.Levels().Count;

    /// <summary>What a click on a line means, as it goes into the address: one value for each dimension. Null for "everything else".</summary>
    public string? Points(ResultRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var first = DashboardRules.Shape(tile.Kind).Drills ? Data.Path.Count : 0;
        return row.Rest != 0 ? null : JsonSerializer.Serialize(row.Keys.Select((x, i) => PointText(i < Result.Dimensions.Count - tile.Split.Count ? first + i : SplitIndex + i - (Result.Dimensions.Count - tile.Split.Count), x)));
    }

    public string Points(PivotLine line, int? column = null)
    {
        ArgumentNullException.ThrowIfNull(line);
        return JsonSerializer.Serialize(line.Keys.Select((x, i) => PointText(i, x)).Concat(column is { } at ? [PointText(tile.Rows.Count, Pivot.Columns[at])] : []));
    }

    /// <summary>Whether somebody has clicked exactly this.</summary>
    public bool IsChosen(string? points) => points is not null && Data.Clicks.Count > 0 && Data.Clicks.Select(x => $"{x.Index}:{x.Key}").ToHashSet().SetEquals(JsonSerializer.Deserialize<string[]>(points)!);

    private static string PointText(int index, object? key) => FormattableString.Invariant($"{index}:{(key is null ? "" : Values.Text(key))}");

    public ChartPicture Picture()
    {
        var result = Result;
        var rows = result.Rows;
        var labels = Distinct(0);
        var places = labels.Select((x, i) => (x.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var units = result.Measures.Select(ChartPicture.Unit).ToList();
        var type = tile.Kind switch { TileKind.Line => "line", TileKind.Combo => "combo", TileKind.Ring => "ring", TileKind.Scatter => "scatter", _ => "bar" };
        var series = new List<ChartSeries>();
        if (tile.Kind == TileKind.Scatter)
        {
            return Cloud(units);
        }

        if (tile.Split.Count > 0)
        {
            series.AddRange(Distinct(1).Select(one => Series(one.Text, rows.Where(x => Id(x, 1) == one.Id), 0, false) with { Rest = one.IsRest, Point = one.IsRest ? null : PointText(SplitIndex, one.Key) }));
        }
        else
        {
            for (var i = 0; i < result.Measures.Count; i++)
            {
                var line = tile.Kind == TileKind.Combo && i >= tile.Measures.Count;
                var one = Series(result.Measures[i].Name, rows, i, false) with { Line = line, Axis = units[i].Shares(units[0]) ? 0 : 1 };
                series.Add(one);
                if (Data.Compare != Compare.None && tile.Kind != TileKind.Combo)
                {
                    series.Add(Series(T("Tile.Compared", one.Name, T("Compare." + Data.Compare)), rows, i, true) with { Before = true, Axis = one.Axis });
                }
            }
        }

        var second = units.Find(x => !x.Shares(units[0]));
        var level = Data.Path.Count;
        return new ChartPicture(type, [.. labels.Select(x => x.Text)], series)
        {
            Lying = tile.Lying, Stacked = tile.Stacked, Area = tile.Area, Marks = tile.Labels, Time = result.Dimensions[0].Grain != TimeGranularity.None, Units = second is null ? [units[0]] : [units[0], second],
            Points = [.. labels.Select(x => x.IsRest ? null : PointText(level, x.Key))], Total = tile.Kind == TileKind.Ring && result.Total is { } total ? Text(result.Measures[0], total.Values[0]) : null,
            Other = labels.FindIndex(x => x.IsRest) is >= 0 and var other ? other : null,
            ChosenPart = Data.Clicks.FirstOrDefault(x => x.Index == SplitIndex && tile.Split.Count > 0) is { } part ? $"{part.Index}:{part.Key}" : null,
            Chosen = Data.Clicks.FirstOrDefault(x => x.Index == level) is { } click ? [.. labels.Select((x, i) => (x, i)).Where(x => !x.x.IsRest && (x.x.Key is null ? null : Values.Text(x.x.Key)) == click.Key).Select(x => x.i)] : null,
        };

        ChartSeries Series(string name, IEnumerable<ResultRow> lines, int measure, bool before)
        {
            var (values, texts) = (new decimal?[labels.Count], Enumerable.Repeat("–", labels.Count).ToArray());
            foreach (var row in lines)
            {
                var (at, value) = (places[Id(row, 0)], before ? row.Compared[measure] : row.Values[measure]);
                (values[at], texts[at]) = (value as decimal?, Text(result.Measures[measure], value));
            }

            return new ChartSeries(name, values, texts);
        }
    }

    /// <summary>One point for each line: across, up and, if there is a third measure, its size.</summary>
    private ChartPicture Cloud(List<ChartUnit> units)
    {
        var groups = tile.Split.Count > 0 ? Distinct(1) : [("", null, T("Tile.All"), false)];
        return new ChartPicture("scatter", [.. Result.Rows.Select(x => Key(x, 0))], [.. groups.Select(group => new ChartSeries(group.Text, Column(group.Id, 1), []) { Rest = group.IsRest })])
        {
            Units = units, Points = [.. Result.Rows.Select(x => PointText(0, x.Keys[0]))], Marks = tile.Labels,
            Across = Column(null, 0), Sizes = Result.Measures.Count > 2 ? Column(null, 2) : null,
            Hints = [.. Result.Rows.Select(x => string.Join("\n", Result.Measures.Select((y, i) => $"{y.Name}: {Text(y, x.Values[i])}")))],
        };

        IReadOnlyList<decimal?> Column(string? group, int measure) => [.. Result.Rows.Select(x => string.IsNullOrEmpty(group) || Id(x, 1) == group ? x.Values[measure] as decimal? : null)];
    }

    /// <summary>The table behind the picture: the values of the axis down, the colours or measures across.</summary>
    public (IReadOnlyList<string> Heads, IReadOnlyList<(string Text, string? Points, IReadOnlyList<string> Cells)> Lines) Behind()
    {
        if (tile.Kind == TileKind.Scatter)
        {
            return ([.. Result.Dimensions.Select(Cells.Heading), .. Result.Measures.Select(x => x.Name)], [.. Result.Rows.Select(x => (Key(x, 0), Points(x), (IReadOnlyList<string>)[.. Enumerable.Range(1, x.Keys.Count - 1).Select(y => Key(x, y)), .. x.Values.Select((y, i) => Text(Result.Measures[i], y))]))]);
        }

        var picture = Picture();
        return ([Cells.Heading(Result.Dimensions[0]), .. picture.Series.Select(x => x.Name)],
            [.. picture.Labels.Select((x, i) => (x, picture.Points![i] is { } point ? JsonSerializer.Serialize(new[] { point }) : null, (IReadOnlyList<string>)[.. picture.Series.Select(y => y.Texts[i])]))]);
    }

    // ---- a heat map

    /// <summary>Rows down, columns across, and for each value how strong its colour is.</summary>
    public (IReadOnlyList<string> Columns, IReadOnlyList<(string Text, IReadOnlyList<(string Text, int Heat, string? Points)> Cells)> Lines) Heat()
    {
        var (down, across) = (Distinct(0), Result.Dimensions[1].Grain == TimeGranularity.None ? Distinct(1) : [.. Distinct(1).OrderBy(x => x.Key is DateOnly day ? day : DateOnly.MaxValue)]);
        var numbers = Result.Rows.Select(x => x.Values[0]).OfType<decimal>().ToList();
        var (least, most) = numbers.Count == 0 ? (0, 1) : (Math.Min(0, numbers.Min()), numbers.Max());
        var cells = Result.Rows.ToDictionary(x => (Id(x, 0), Id(x, 1)));
        return ([.. across.Select(x => x.Text)], [.. down.Select(x => (x.Text, (IReadOnlyList<(string, int, string?)>)[.. across.Select(y => cells.TryGetValue((x.Id, y.Id), out var row) && row.Values[0] is { } value
            ? (Text(Result.Measures[0], value), value is decimal number && most > least ? 1 + (int)Math.Min(Heats - 1, Math.Floor((number - least) / (most - least) * Heats)) : 1, Points(row)) : ("–", 0, null))]))]);
    }

    /// <summary>The values of a dimension in the order they come.</summary>
    private List<(string Id, object? Key, string Text, bool IsRest)> Distinct(int dimension) => [.. Result.Rows.DistinctBy(x => Id(x, dimension)).Select(x => (Id(x, dimension), x.Keys[dimension], Key(x, dimension), x.IsRest(dimension)))];

    private static string Id(ResultRow row, int dimension) => row.IsRest(dimension) ? "\u0001" : row.Keys[dimension] is { } key ? "k" + Values.Text(key) : "\0";

    private static string T(string key, params object?[] values) => PageTexts.Get(key, values);
}
