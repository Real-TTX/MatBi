using MatBi.Core.Enums;
using MatBi.Core.Model;

namespace MatBi.Web.Infrastructure;

/// <summary>The result of a query as people read it: texts for the table, and what the picture needs.</summary>
public sealed class ResultView(QueryResult result, string wanted, Compare compare)
{
    /// <summary>More lines or series than this are too many for a picture; the table has all of them.</summary>
    private const int MostPoints = 400;
    private const int MostBars = 25;
    private const int MostSeries = 7;

    public QueryResult Result => result;

    public bool Compares => compare != Compare.None;

    /// <summary>The change is only a sensible number between two periods.</summary>
    public bool ShowsChange => compare is Compare.PreviousPeriod or Compare.PreviousYear;

    public string ComparedName(ResultMeasure measure) => $"{measure.Name} ({PageTexts.Get("Compare." + compare)})";

    public string Key(ResultRow row, int dimension) => row.IsRest(dimension) ? PageTexts.Get("Tile.Rest") : Cells.Key(row.Keys[dimension], result.Dimensions[dimension].Grain);

    /// <summary>A value with the format of its measure. Nothing there is a dash, not a zero.</summary>
    public string Value(int measure, object? value) => Cells.Number(result.Measures[measure], value);

    /// <summary>By how much a value has changed, in percent of the other one.</summary>
    public static decimal? Change(object? now, object? before) => now is decimal a && before is decimal b && b != 0 ? (a - b) / Math.Abs(b) : null;

    public static string Percent(decimal change) => (change > 0 ? "+" : "") + Cells.Number(new ResultMeasure(0, "", NumberFormat.Percent, 1, null), change);

    /// <summary>What js/charts.js draws, or null when there is nothing to draw.</summary>
    public ChartPicture? Chart()
    {
        if (result.Dimensions.Count == 0 || result.Measures.Count == 0 || result.Rows.Count == 0 || wanted == "table")
        {
            return null;
        }

        var time = result.Dimensions[0].Grain != TimeGranularity.None;
        var type = wanted switch { "pie" => "ring", "" => time && result.Rows.Select(x => x.Keys[0]).Distinct().Count() > 2 ? "line" : "bar", _ => wanted };
        var keys = result.Rows.Select(x => Key(x, 0)).Distinct().Take(time || type == "line" ? MostPoints : type == "ring" ? 8 : MostBars).ToList();
        var places = keys.Select((x, i) => (x, i)).ToDictionary(x => x.x, x => x.i);
        var units = result.Measures.Select(ChartPicture.Unit).ToList();
        var series = new List<ChartSeries>();
        if (result.Dimensions.Count > 1)
        {
            foreach (var group in result.Rows.GroupBy(x => Key(x, 1)).Take(MostSeries))
            {
                series.Add(Line(group.Key, group, 0, false));
            }
        }
        else
        {
            for (var i = 0; i < Math.Min(result.Measures.Count, MostSeries); i++)
            {
                series.Add(Line(result.Measures[i].Name, result.Rows, i, false));
                if (Compares && type != "ring")
                {
                    series.Add(Line(ComparedName(result.Measures[i]), result.Rows, i, true));
                }
            }
        }

        return series.TrueForAll(x => x.Values.All(y => y is null)) ? null : new ChartPicture(type, keys, type == "ring" ? series[..1] : series)
        {
            Other = result.Rows.FirstOrDefault(x => x.IsRest(0)) is { } rest && places.TryGetValue(Key(rest, 0), out var other) ? other : null, Lying = wanted.Length == 0 && !time, Time = time, Units = result.Dimensions.Count == 1 && units.Find(x => !x.Shares(units[0])) is { } second ? [units[0], second] : units[..1],
        };

        ChartSeries Line(string name, IEnumerable<ResultRow> rows, int measure, bool before)
        {
            var (values, texts) = (new decimal?[keys.Count], Enumerable.Repeat("–", keys.Count).ToArray());
            foreach (var row in rows)
            {
                if (places.TryGetValue(Key(row, 0), out var at))
                {
                    var value = before ? row.Compared[measure] : row.Values[measure];
                    (values[at], texts[at]) = (value as decimal?, Value(measure, value));
                }
            }

            return new ChartSeries(name, values, texts) { Before = before, Axis = units[measure].Shares(units[0]) ? 0 : 1 };
        }
    }
}
