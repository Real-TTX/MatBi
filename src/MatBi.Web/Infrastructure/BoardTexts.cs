using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Dashboards;
using Microsoft.AspNetCore.Html;

namespace MatBi.Web.Infrastructure;

/// <summary>The words of a dashboard: titles nobody has written, periods, values that were clicked.</summary>
public static partial class BoardTexts
{
    /// <summary>The periods people choose from, the short ones first.</summary>
    public static IReadOnlyList<PeriodKind> Periods { get; } =
    [
        PeriodKind.Today, PeriodKind.Last7Days, PeriodKind.Last30Days, PeriodKind.Last90Days, PeriodKind.Last12Months, PeriodKind.ThisWeek, PeriodKind.ThisMonth, PeriodKind.LastMonth, PeriodKind.ThisQuarter, PeriodKind.LastQuarter,
        PeriodKind.ThisYear, PeriodKind.LastYear, PeriodKind.Between,
    ];

    public static IHtmlContent Icon(TileKind kind) => new HtmlString($"<svg class=\"mat-icon bi-t\" aria-hidden=\"true\" focusable=\"false\"><use href=\"#bi-t-{kind}\"></use></svg>");

    public static string Kind(TileKind kind) => T("TileKind." + kind);

    /// <summary>The name of a page, or its place when it has none.</summary>
    public static string Page(DashboardDocument document, DashboardPage page)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(page);
        return page.Name.Length > 0 ? page.Name : T("Board.Page", document.Pages.ToList().IndexOf(page) + 1);
    }

    /// <summary>What a link shows, in a sentence.</summary>
    public static string Shows(LinkScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (!scope.Any)
        {
            return PageTexts.Get("Share.Shows.None");
        }

        var open = scope.Open.Count == 0 ? null : PageTexts.Get("Share.Shows.Open", string.Join(" · ", scope.Open.Select(x => $"{x.Column}: {string.Join(", ", x.Values.Take(5).Select(y => y.Length == 0 ? PageTexts.Get("Explore.NoValue") : y))}{(x.Values.Count > 5 ? " …" : "")}")));
        var closed = scope.Closed.Count == 0 ? null : PageTexts.Get("Share.Shows.Closed", string.Join(", ", scope.Closed));
        return open is null && closed is null ? PageTexts.Get("Share.Shows.All") : string.Join(" ", new[] { open, closed }.OfType<string>());
    }

    /// <summary>The title of a tile: the written one, else what it shows. Null for a text and an image without one.</summary>
    /// <param name="level">How many steps down somebody has gone.</param>
    public static string? Title(DashboardTile tile, BoardNames names, int level = 0)
    {
        ArgumentNullException.ThrowIfNull(tile);
        ArgumentNullException.ThrowIfNull(names);
        if (tile.Title is not null || tile.Kind is TileKind.Text or TileKind.Image)
        {
            return tile.Title;
        }

        var measures = tile.Measures.Concat(tile.Lines).Select(x => names.Measures.GetValueOrDefault(x)?.Name).OfType<string>().ToList();
        var numbers = measures.Count > 2 ? T("Tile.Title.More", measures[0], measures[1]) : And(measures);
        var levels = tile.Levels();
        var dimensions = (DashboardRules.Shape(tile.Kind).Drills && level < levels.Count ? [levels[level]] : tile.Rows).Concat(tile.Split).Select(x => Dimension(x, names)).OfType<string>().ToList();
        var by = And(dimensions);
        return numbers.Length > 0 && by.Length > 0 ? T("Explore.By", numbers, by) : numbers + by is { Length: > 0 } one ? one : Kind(tile.Kind);
    }

    /// <summary>One, two and three.</summary>
    private static string And(IReadOnlyList<string> words) => words.Count < 2 ? string.Concat(words) : T("Tile.Title.And", string.Join(", ", words.SkipLast(1)), words[^1]);

    /// <summary>A date is called by its step: "Monat" and not "Datum (Monat)".</summary>
    public static string? Dimension(QueryDimension dimension, BoardNames names)
    {
        ArgumentNullException.ThrowIfNull(dimension);
        return names.Columns.TryGetValue(dimension.Column, out var column) ? dimension.Grain == TimeGranularity.None ? column.Name : T("Grain." + dimension.Grain) : null;
    }

    public static string Period(QueryPeriod period)
    {
        ArgumentNullException.ThrowIfNull(period);
        return period.Kind != PeriodKind.Between ? T("Period." + period.Kind)
            : period is { From: { } from, To: { } to } ? $"{Cells.Text(from)} – {Cells.Text(to)}" : period.From is { } since ? T("Period.Since", Cells.Text(since)) : period.To is { } until ? T("Period.Until", Cells.Text(until)) : T("Period.All");
    }

    /// <summary>What was chosen above the tiles and by clicks: the name and what it lets through, with the days a period stands for today.</summary>
    public static IEnumerable<(string Name, string Text)> Chosen(DashboardDocument document, DashboardPage page, BoardState state, BoardNames names, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(state);
        var view = new BoardView(document, page, state, names, new TilePlace("", null));
        foreach (var filter in document.Filters)
        {
            if (view.Values(filter) is { Count: > 0 } values)
            {
                yield return (view.Label(filter), filter.Kind switch { FilterControl.Period => Days(filter.Column, values[0], today), FilterControl.Range => Range(values[0]), _ => string.Join(", ", view.Chosen(filter).Take(12).Select(x => x.Label)) + (values.Count > 12 ? " …" : "") });
            }
        }

        foreach (var point in state.Clicks)
        {
            yield return (names.Columns.GetValueOrDefault(point.Dimension.Column)?.Name ?? "", Point(point, names));
        }
    }

    private static string Range(string value)
    {
        var (from, to) = FilterValues.Range(value);
        return string.Join(" ", new[] { from is { } a ? T("Pdf.AtLeast", Cells.Text(a)) : null, to is { } b ? T("Pdf.AtMost", Cells.Text(b)) : null }.OfType<string>());
    }

    private static string Days(long column, string value, DateOnly today)
    {
        var (kind, from, to) = FilterValues.Period(value);
        var period = new QueryPeriod(column, kind, from, to);
        return kind != PeriodKind.Between && PeriodRules.Days(period, today) is ({ } first, { } last) ? $"{Period(period)} ({(first == last ? Cells.Text(first) : $"{Cells.Text(first)} – {Cells.Text(last)}")})" : Period(period);
    }

    /// <summary>A clicked value as people read it.</summary>
    public static string Point(BoardPoint point, BoardNames names)
    {
        ArgumentNullException.ThrowIfNull(point);
        ArgumentNullException.ThrowIfNull(names);
        if (point.Key is null)
        {
            return T("Explore.NoValue");
        }

        if (point.Days is { } days)
        {
            return Cells.Key(days.From, point.Dimension.Grain);
        }

        var type = names.Columns.GetValueOrDefault(point.Dimension.Column)?.Type ?? ColumnType.Text;
        return type != ColumnType.Text && Values.TryRead(point.Key, type, Notation.English, TimeZoneInfo.Utc, out var value) ? Cells.Text(value) : point.Key;
    }

    /// <summary>The text of a tile. A few signs make it look like something, everything else stays a sign: # heading, ## smaller, - list, **bold**, *italic*, [link](https://…).</summary>
    public static IHtmlContent Html(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (html, list, paragraph) = (new StringBuilder(), false, new List<string>());
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n').Append(""))
        {
            var line = raw.Trim();
            var item = line.StartsWith("- ", StringComparison.Ordinal);
            var heading = line.StartsWith("## ", StringComparison.Ordinal) ? "h4" : line.StartsWith("# ", StringComparison.Ordinal) ? "h3" : null;
            if (paragraph.Count > 0 && (line.Length == 0 || item || heading is not null))
            {
                html.Append("<p>").AppendJoin("<br>", paragraph).Append("</p>");
                paragraph.Clear();
            }

            if (list && !item)
            {
                html.Append("</ul>");
            }

            if (item)
            {
                html.Append(list ? "<li>" : "<ul><li>").Append(Inline(line[2..])).Append("</li>");
            }
            else if (heading is not null)
            {
                html.Append('<').Append(heading).Append('>').Append(Inline(line.TrimStart('#').Trim())).Append("</").Append(heading).Append('>');
            }
            else if (line.Length > 0)
            {
                paragraph.Add(Inline(line));
            }

            list = item;
        }

        return new HtmlString(html.ToString());
    }

    // everything is encoded first, so the only tags are the ones written here
    private static string Inline(string text) => Italic().Replace(Bold().Replace(Link().Replace(HtmlEncoder.Default.Encode(text), "<a href=\"$2\" target=\"_blank\" rel=\"noopener noreferrer\">$1</a>"), "<strong>$1</strong>"), "<em>$1</em>");

    [GeneratedRegex(@"\[([^\[\]]{1,200})\]\((https?://[^\s()]{1,500})\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"\*\*([^*]+)\*\*")]
    private static partial Regex Bold();

    [GeneratedRegex(@"(?<![\w*])\*([^*]+)\*(?![\w*])")]
    private static partial Regex Italic();

    private static string T(string key, params object?[] values) => PageTexts.Get(key, values);
}
