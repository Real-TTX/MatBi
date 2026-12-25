using System.Globalization;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Model;
using Microsoft.Extensions.Primitives;

namespace MatBi.Web.Infrastructure;

/// <summary>One line of the filters: column, kind and values, several of them separated by a semicolon.</summary>
public sealed record FilterLine(string Column, FilterKind Kind, string Values);

/// <summary>
/// The fields a query is chosen with, on the page "Explore" and for calculated tables. They read from an address or a form and write an address again, so that a view can be shared.
/// </summary>
public sealed class QuerySelection
{
    private const int FilterLines = 20;
    private readonly Catalog _catalog;
    private readonly Dictionary<long, (CatalogColumn Column, string Table)> _columns;

    public QuerySelection(Catalog catalog, IEnumerable<KeyValuePair<string, StringValues>> fields)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
        _columns = catalog.Tables.SelectMany(x => x.Columns.Select(y => (Column: y, Table: x.Name))).ToDictionary(x => x.Column.Id);
        var all = fields.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        string One(string name) => all.TryGetValue(name, out var values) ? values.ToString().Trim() : "";
        (Measures, Dimension, Split, PeriodColumn, From, To, Sort, Chart) = (One("m"), One("d"), One("s"), One("p"), One("from"), One("to"), One("o"), One("g"));
        Period = Known<PeriodKind>(One("pk"));
        Compare = Known<Compare>(One("c")) ?? Compare.None;
        Top = int.TryParse(One("n"), NumberStyles.None, CultureInfo.InvariantCulture, out var top) && top <= DashboardRules.MostTop ? top : 0;
        var (columns, kinds, texts) = (all.GetValueOrDefault("f"), all.GetValueOrDefault("fk"), all.GetValueOrDefault("fv"));
        Filters = [.. Enumerable.Range(0, Math.Min(columns.Count, FilterLines)).Where(x => !string.IsNullOrEmpty(columns[x]))
            .Select(x => new FilterLine(columns[x]!, x < kinds.Count ? Known<FilterKind>(kinds[x]) ?? FilterKind.In : FilterKind.In, x < texts.Count ? texts[x] ?? "" : ""))];
    }

    public QuerySelection(Catalog catalog, DataQuery query, string chart = "") : this(catalog, Fields(query, chart))
    {
    }

    /// <summary>Numbers of measures, separated by commas.</summary>
    public string Measures { get; }

    /// <summary>A column, for days with the grain behind a colon: <c>12:3</c>.</summary>
    public string Dimension { get; }

    public string Split { get; }

    public string PeriodColumn { get; private set; }

    public PeriodKind? Period { get; }

    public string From { get; }

    public string To { get; }

    public Compare Compare { get; }

    /// <summary>Only the largest, the others together as one more value. 0 for all.</summary>
    public int Top { get; }

    public string Sort { get; }

    /// <summary>Which picture: empty for the one that fits.</summary>
    public string Chart { get; }

    public IReadOnlyList<FilterLine> Filters { get; }

    public bool IsEmpty => Measures.Length == 0 && Dimension.Length == 0;

    public IReadOnlyList<Choice> MeasureChoices => [.. _catalog.Measures.Select(x => new Choice(x.Id.ToString(CultureInfo.InvariantCulture), x.Name, x.Table))];

    /// <summary>Every column; a date once for each step.</summary>
    public IReadOnlyList<Choice> DimensionChoices => [.. _catalog.Tables.SelectMany(table => table.Columns.SelectMany(column => column.Type is ColumnType.Date or ColumnType.DateTime
        ? Steps.Select(step => new Choice(Text(column.Id, step), $"{column.Name} ({PageTexts.Get("Grain." + step)})", table.Name)) : [new Choice(Text(column.Id, TimeGranularity.None), column.Name, table.Name)]))];

    public IReadOnlyList<Choice> ColumnChoices => [.. _catalog.Tables.SelectMany(table => table.Columns.Select(column => new Choice(Text(column.Id, TimeGranularity.None), column.Name, table.Name)))];

    public IReadOnlyList<Choice> DateChoices => [.. _catalog.Tables.OrderByDescending(x => x.Kind == TableKind.Calendar).SelectMany(table => table.Columns.Where(x => x.Type is ColumnType.Date or ColumnType.DateTime)
        .Select(column => new Choice(Text(column.Id, TimeGranularity.None), column.Name, table.Name)))];

    public static IReadOnlyList<Choice> PeriodChoices => [new("", PageTexts.Get("Period.All")), .. BoardTexts.Periods.Select(x => new Choice(x.ToString(), PageTexts.Get("Period." + x)))];

    public static IReadOnlyList<Choice> CompareChoices => [.. Enum.GetValues<Compare>().Select(x => new Choice(x.ToString(), PageTexts.Get("Compare." + x)))];

    public IReadOnlyList<Choice> TopChoices => [new("", PageTexts.Get("Explore.Top.All")), .. new[] { 3, 5, 10, 20, 50 }.Append(Top).Where(x => x > 0).Distinct().Order().Select(x => new Choice(x.ToString(CultureInfo.InvariantCulture), PageTexts.Get("Explore.Top.Some", x)))];

    public static IReadOnlyList<Choice> KindChoices => [.. Enum.GetValues<FilterKind>().Select(x => new Choice(x.ToString(), PageTexts.Get("FilterKind." + x)))];

    public static IReadOnlyList<Choice> ChartChoices => [new("", PageTexts.Get("Chart.Auto")), .. ChartNames.Select(x => new Choice(x, PageTexts.Get("Chart." + x)))];

    public static IReadOnlyList<string> ChartNames { get; } = ["bar", "line", "pie", "table"];

    private static TimeGranularity[] Steps { get; } = [TimeGranularity.Month, TimeGranularity.Quarter, TimeGranularity.Year, TimeGranularity.Week, TimeGranularity.Day];

    /// <summary>The query the fields mean. A field nobody can have chosen is left to the service, which refuses it.</summary>
    public DataQuery Query()
    {
        var dimensions = new[] { Dimension, Split }.Where(x => x.Length > 0).Select(ReadDimension).ToList();
        QueryPeriod? period = null;
        if (Period is { } kind)
        {
            if (PeriodColumn.Length == 0)
            {
                PeriodColumn = dimensions.Where(x => x.Grain != TimeGranularity.None).Select(x => Text(x.Column, TimeGranularity.None)).FirstOrDefault() ?? (DateChoices is [var first, ..] ? first.Value : "");
            }

            period = new QueryPeriod(Number(PeriodColumn), kind, Day(From), Day(To));
        }

        var limited = Measures.Length > 0 && Top > 0 ? dimensions.FindIndex(x => x.Grain == TimeGranularity.None) : -1;
        return new DataQuery
        {
            Measures = [.. Measures.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Number)], Dimensions = dimensions, Period = period, Compare = Compare, Tops = limited < 0 ? [] : [new QueryTop(limited, Top, true)],
            Filters = [.. Filters.Select(x => new QueryFilter(Number(x.Column), x.Kind, x.Kind is FilterKind.Empty or FilterKind.Filled ? [] : Parts(x.Values)))],
            Sort = Sort.Length > 0 && int.TryParse(Sort.TrimEnd('d'), NumberStyles.None, CultureInfo.InvariantCulture, out var sort) ? new QuerySort(sort, Sort.EndsWith('d')) : null,
        };
    }

    /// <summary>The query in one line, written from what is calculated: Umsatz je Region · Dieses Jahr · Region ist Nord.</summary>
    public string Describe()
    {
        static string Label(IReadOnlyList<Choice> choices, string value) => choices.FirstOrDefault(x => x.Value == value)?.Label ?? value;
        var numbers = string.Join(", ", Measures.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => Label(MeasureChoices, x)));
        var by = string.Join(", ", new[] { Dimension, Split }.Where(x => x.Length > 0).Select(x => Label(DimensionChoices, x)));
        var parts = new List<string> { numbers.Length > 0 && by.Length > 0 ? PageTexts.Get("Explore.By", numbers, by) : numbers + by };
        if (Period is { } period)
        {
            parts.Add(period != PeriodKind.Between ? Label(PeriodChoices, period.ToString())
                : string.Join(" ", new[] { ("Explore.From", From), ("Explore.To", To) }.Where(x => Day(x.Item2) is not null).Select(x => $"{PageTexts.Get(x.Item1)} {Day(x.Item2):d}")));
        }

        parts.AddRange(Filters.Select(x => $"{Label(ColumnChoices, x.Column)} {Label(KindChoices, x.Kind.ToString())} {(x.Kind is FilterKind.Empty or FilterKind.Filled ? "" : string.Join(", ", Parts(x.Values)))}".Trim()));
        if (Query().Tops is [var top])
        {
            parts.Add(PageTexts.Get("Explore.Top.Some", top.Count));
        }

        if (Compare != Compare.None)
        {
            parts.Add($"{PageTexts.Get("Explore.Compare")}: {Label(CompareChoices, Compare.ToString())}");
        }

        return string.Join(" · ", parts.Where(x => x.Length > 0));
    }

    /// <summary>The same view as a tile of a dashboard.</summary>
    public DashboardTile Tile(string id)
    {
        var query = Query();
        var (dimensions, time) = (query.Dimensions, query.Dimensions.Count > 0 && query.Dimensions[0].Grain != TimeGranularity.None);
        var kind = Chart == "table" || dimensions.Count == 0 && query.Measures.Count != 1 || query.Measures.Count == 0 ? TileKind.Table : dimensions.Count == 0 ? TileKind.Number
            : Chart == "pie" && dimensions.Count == 1 ? TileKind.Ring : Chart == "line" || Chart.Length == 0 && time ? TileKind.Line : TileKind.Bar;
        var by = query.Sort is not { } sort ? null : sort.Column < dimensions.Count ? "c" + dimensions[sort.Column].Column.ToString(CultureInfo.InvariantCulture)
            : sort.Column - dimensions.Count < query.Measures.Count ? "m" + query.Measures[sort.Column - dimensions.Count].ToString(CultureInfo.InvariantCulture) : null;
        return new DashboardTile
        {
            Id = id, Kind = kind, Measures = query.Measures, Rows = kind == TileKind.Table ? dimensions : [.. dimensions.Take(1)], Split = kind == TileKind.Table ? [] : [.. dimensions.Skip(1)], Filters = query.Filters, Period = query.Period,
            Compare = query.Compare, Top = query.Tops is [{ Dimension: 0 } top] ? top.Count : 0, Sort = by is null ? null : new TileSort(by, query.Sort!.Descending), Lying = kind == TileKind.Bar && !time && Chart.Length == 0, Stacked = kind == TileKind.Bar && dimensions.Count > 1,
        };
    }

    /// <summary>The part of the address behind the question mark.</summary>
    /// <param name="sort">Another order than now.</param>
    public string Address(string? sort = null, string? chart = null)
    {
        var fields = Fields(Query(), chart ?? Chart).Where(x => x.Key != "o").ToList();
        if ((sort ?? Sort) is { Length: > 0 } order)
        {
            fields.Add(new("o", order));
        }

        return string.Join("&", fields.SelectMany(x => x.Value.Select(y => $"{x.Key}={Uri.EscapeDataString(y ?? "")}")));
    }

    private static List<KeyValuePair<string, StringValues>> Fields(DataQuery query, string chart)
    {
        ArgumentNullException.ThrowIfNull(query);
        var fields = new List<KeyValuePair<string, StringValues>>();
        void Add(string name, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                fields.Add(new(name, value));
            }
        }

        Add("m", string.Join(",", query.Measures.Select(x => x.ToString(CultureInfo.InvariantCulture))));
        Add("d", query.Dimensions.Count > 0 ? Text(query.Dimensions[0].Column, query.Dimensions[0].Grain) : null);
        Add("s", query.Dimensions.Count > 1 ? Text(query.Dimensions[1].Column, query.Dimensions[1].Grain) : null);
        if (query.Period is { } period)
        {
            Add("pk", period.Kind.ToString());
            Add("p", Text(period.Column, TimeGranularity.None));
            Add("from", period.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            Add("to", period.To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        Add("c", query.Compare == Compare.None ? null : query.Compare.ToString());
        if (query.Filters.Count > 0)
        {
            fields.Add(new("f", query.Filters.Select(x => Text(x.Column, TimeGranularity.None)).ToArray()));
            fields.Add(new("fk", query.Filters.Select(x => x.Kind.ToString()).ToArray()));
            fields.Add(new("fv", query.Filters.Select(x => string.Join("; ", x.Values.Select(y => y.Replace("\\", "\\\\", StringComparison.Ordinal).Replace(";", "\\;", StringComparison.Ordinal)))).ToArray()));
        }

        Add("n", query.Tops is [var top, ..] ? top.Count.ToString(CultureInfo.InvariantCulture) : null);
        Add("o", query.Sort is { } sort ? sort.Column.ToString(CultureInfo.InvariantCulture) + (sort.Descending ? "d" : "") : null);
        Add("g", chart);
        return fields;
    }

    /// <summary>Splits at semicolons; one that belongs to the value has a backslash in front.</summary>
    private static List<string> Parts(string text)
    {
        var (values, value) = (new List<string>(), new System.Text.StringBuilder());
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                value.Append(text[++i]);
            }
            else if (text[i] == ';')
            {
                values.Add(value.ToString().Trim());
                value.Clear();
            }
            else
            {
                value.Append(text[i]);
            }
        }

        values.Add(value.ToString().Trim());
        return values;
    }

    private QueryDimension ReadDimension(string text)
    {
        var parts = text.Split(':');
        return new QueryDimension(Number(parts[0]), parts.Length > 1 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var grain) ? (TimeGranularity)grain
            : _columns.TryGetValue(Number(parts[0]), out var column) && column.Column.Type == ColumnType.DateTime ? TimeGranularity.Day : TimeGranularity.None);
    }

    private static string Text(long column, TimeGranularity grain) => grain == TimeGranularity.None ? column.ToString(CultureInfo.InvariantCulture) : FormattableString.Invariant($"{column}:{(int)grain}");

    private static long Number(string? text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1;

    private static DateOnly? Day(string text) => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    private static T? Known<T>(string? text) where T : struct, Enum => Enum.TryParse<T>(text, out var value) && Enum.IsDefined(value) && !char.IsAsciiDigit(text![0]) ? value : null;
}
