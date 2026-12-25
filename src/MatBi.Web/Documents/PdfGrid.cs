using MatBi.Core.Dashboards;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Dashboards;
using MatBi.Web.Infrastructure;
using PdfSharp.Drawing;

namespace MatBi.Web.Documents;

/// <param name="Span">How many columns it goes over.</param>
internal sealed record PdfCell(string Text, bool Right = false, bool Faint = false, int Span = 1, double Indent = 0, XColor? Back = null);

/// <param name="Strong">A subtotal or the total.</param>
internal sealed record PdfLine(IReadOnlyList<PdfCell> Cells, bool Strong = false);

/// <summary>A table on paper. It knows how wide it wants to be, and draws the lines and columns there is room for.</summary>
/// <param name="Labels">The first columns, which stand again when the others need another round.</param>
/// <param name="Block">Columns that stay beside each other: the measures below one head.</param>
internal sealed class PdfGrid(IReadOnlyList<PdfLine> heads, IReadOnlyList<PdfLine> lines, PdfLine? total, int labels, int block = 1)
{
    private const double Pad = 5;
    private const double Least = 44;

    /// <summary>1, or a little less for a table that then finds room.</summary>
    private double Size
    {
        get;
        set => (field, Plain, Bold) = (value, PdfPaper.Font(7.6 * value), PdfPaper.Font(7.6 * value, true));
    }

    = 1;

    private XFont Plain { get; set; } = PdfPaper.Font(7.6);

    private XFont Bold { get; set; } = PdfPaper.Font(7.6, true);

    public double Height => 14.5 * Size;

    public IReadOnlyList<PdfLine> Lines => lines;

    public int Columns { get; } = heads[^1].Cells.Sum(x => x.Span) is var last && heads.Count > 0 ? Math.Max(last, heads[0].Cells.Sum(x => x.Span)) : 0;

    public double HeadHeight => heads.Count * Height;

    /// <summary>As high as with all of its lines.</summary>
    public double Whole => HeadHeight + (lines.Count + (total is null ? 0 : 1)) * Height;

    /// <summary>How wide each column wants to be, so that nothing is cut off; a very long text is all the same.</summary>
    public double[] Widths(PdfPaper paper)
    {
        var widths = Enumerable.Repeat(Least / 2, Columns).ToArray();
        foreach (var (line, strong) in heads.Select(x => (x, true)).Concat(lines.Take(400).Select(x => (x, x.Strong))).Concat(total is null ? [] : [(total, true)]))
        {
            var at = 0;
            foreach (var cell in line.Cells)
            {
                if (cell.Span == 1 && cell.Text.Length > 0)
                {
                    var most = at < labels ? 210 : 130;
                    widths[at] = Math.Max(widths[at], Math.Min(most, cell.Text.Length > 90 ? most : paper.Wide(cell.Text, strong ? Bold : Plain) + 2 * Pad + cell.Indent));
                }

                at += cell.Span;
            }
        }

        // a head over several columns needs its room as well
        foreach (var line in heads)
        {
            var at = 0;
            foreach (var cell in line.Cells)
            {
                var missing = cell.Span > 1 ? Math.Min(150, paper.Wide(cell.Text, Bold) + 2 * Pad) - widths.Skip(at).Take(cell.Span).Sum() : 0;
                for (var i = at; missing > 0 && i < at + cell.Span; i++)
                {
                    widths[i] += missing / cell.Span;
                }

                at += cell.Span;
            }
        }

        return widths;
    }

    /// <summary>The columns in rounds that fit into the width, each with the labels in front.</summary>
    public IReadOnlyList<(int From, int To)> Rounds(double[] widths, double width)
    {
        var own = widths.Take(labels).Sum();
        var rounds = new List<(int, int)>();
        var from = labels;
        while (from < Columns)
        {
            var (to, used) = (from, own);
            while (to < Columns)
            {
                var next = widths.Skip(to).Take(block).Sum();
                if (to > from && used + next > width)
                {
                    break;
                }

                (used, to) = (used + next, Math.Min(Columns, to + block));
            }

            rounds.Add((from, to));
            from = to;
        }

        return rounds.Count == 0 ? [(labels, labels)] : rounds;
    }

    /// <summary>Whether all of it can be read in a place. The letters may get a little smaller for that, and a label may lose a little of its width.</summary>
    public bool Fits(PdfPaper paper, double width, double height)
    {
        foreach (var size in new[] { 1, 0.92, 0.84 })
        {
            Size = size;
            if (Whole <= height + 1 && Widths(paper).Select((x, i) => i < labels ? Math.Min(x, Least * 1.6) : x).Sum() <= width + 1)
            {
                return true;
            }
        }

        Size = 1;
        return false;
    }

    /// <summary>Draws the head and as many lines as there is room for.</summary>
    /// <returns>The first line that did not fit, and where the next thing may stand.</returns>
    public (int Next, double Y) Draw(PdfPaper paper, double x, double y, double width, double bottom, int from, (int From, int To)? round = null)
    {
        var (first, last) = round ?? (labels, Columns);
        var wanted = Widths(paper);
        var places = Enumerable.Range(0, labels).Concat(Enumerable.Range(first, last - first)).ToList();
        var widths = places.Select(i => wanted[i]).ToArray();
        var sum = widths.Sum();
        if (sum > width)
        {
            // the labels give first, then everybody the same share
            var own = widths.Take(labels).Sum();
            var rest = sum - own;
            var given = Math.Max(Math.Min(own, labels * Least), width - rest);
            for (var i = 0; i < widths.Length; i++)
            {
                widths[i] *= i < labels ? own > 0 ? given / own : 1 : rest > 0 ? (width - given) / rest : 1;
            }
        }
        else if (sum > 0)
        {
            for (var i = 0; i < widths.Length; i++)
            {
                widths[i] *= width / sum;
            }
        }

        foreach (var head in heads)
        {
            Line(paper, head, places, widths, x, y, true, false);
            y += Height;
        }

        paper.Line(PdfInk.Line, 0.8, x, y, x + width, y);
        var at = from;
        for (; at < lines.Count && y + Height <= bottom + 0.5; at++)
        {
            Line(paper, lines[at], places, widths, x, y, lines[at].Strong, at < lines.Count - 1 || total is not null);
            y += Height;
        }

        if (at == lines.Count && total is not null)
        {
            if (y + Height > bottom + 0.5)
            {
                return (at, y);
            }

            paper.Line(PdfInk.Muted, 0.6, x, y, x + width, y);
            Line(paper, total, places, widths, x, y, true, false);
            return (at + 1, y + Height);
        }

        return (at == lines.Count ? at + 1 : at, y);
    }

    /// <summary>Behind the last line, with the total counted as one.</summary>
    public int End => lines.Count + 1;

    private void Line(PdfPaper paper, PdfLine line, List<int> places, double[] widths, double x, double y, bool bold, bool ruled)
    {
        var whole = widths.Sum();
        if (line.Strong && !line.Cells.Any(c => c.Back is not null) && ruled)
        {
            paper.Page.DrawRectangle(new XSolidBrush(PdfInk.Soft), x, y, whole, Height);
        }

        var (at, right) = (0, x);
        foreach (var cell in line.Cells)
        {
            var wide = 0.0;
            for (var i = at; i < at + cell.Span; i++)
            {
                wide += places.IndexOf(i) is >= 0 and var place ? widths[place] : 0;
            }

            at += cell.Span;
            if (wide <= 0)
            {
                continue;
            }

            if (cell.Back is { } back)
            {
                paper.Page.DrawRectangle(new XSolidBrush(back), right + 0.7, y + 0.7, wide - 1.4, Height - 1.4);
            }

            var font = bold ? Bold : Plain;
            var text = paper.Short(cell.Text, font, wide - 2 * Pad - cell.Indent + 0.5);
            paper.Text(text, font, cell.Faint ? PdfInk.Muted : PdfInk.Text, cell.Right ? right + wide - Pad : right + Pad + cell.Indent, y + Height - 4.6 * Size, cell.Right ? Side.Right : Side.Left);
            right += wide;
        }

        if (ruled)
        {
            paper.Line(PdfInk.Line, 0.4, x, y + Height, x + whole, y + Height);
        }
    }

    // ---- the tiles as tables

    public static PdfGrid Of(TileView view) => view.Tile.Kind switch { TileKind.Table => Table(view), TileKind.Pivot => Pivot(view), TileKind.Heat => Heat(view), _ => Behind(view) };

    private static PdfGrid Table(TileView view)
    {
        var (result, compare) = (view.Result, view.Data.Compare);
        var change = compare is Compare.PreviousPeriod or Compare.PreviousYear;
        var heads = result.Dimensions.Select(x => new PdfCell(Cells.Heading(x), Cells.IsNumber(x.Type))).ToList();
        foreach (var measure in result.Measures)
        {
            heads.Add(new PdfCell(measure.Name, true));
            heads.AddRange(compare == Compare.None ? [] : [new PdfCell(T("Compare." + compare), true)]);
            heads.AddRange(change ? [new PdfCell(T("Explore.Change"), true)] : []);
        }

        var lines = result.Rows.Select(row => new PdfLine([.. row.Keys.Select((_, i) => new PdfCell(view.Key(row, i), Cells.IsNumber(result.Dimensions[i].Type))), .. Numbers(row)])).ToList();
        var total = result.Total is { } sum && result.Dimensions.Count > 0 ? new PdfLine([new PdfCell(T("Explore.Total")), .. Enumerable.Repeat(new PdfCell(""), result.Dimensions.Count - 1), .. Numbers(sum)], true) : null;
        return new PdfGrid([new PdfLine(heads)], lines, total, Math.Min(result.Dimensions.Count, 2));

        IEnumerable<PdfCell> Numbers(ResultRow row)
        {
            for (var i = 0; i < row.Values.Count; i++)
            {
                yield return new PdfCell(TileView.Text(result.Measures[i], row.Values[i]), true);
                if (compare != Compare.None)
                {
                    yield return new PdfCell(TileView.Text(result.Measures[i], row.Compared.ElementAtOrDefault(i)), true, true);
                }

                if (change)
                {
                    yield return new PdfCell(ResultView.Change(row.Values[i], row.Compared.ElementAtOrDefault(i)) is { } share ? ResultView.Percent(share) : "–", true);
                }
            }
        }
    }

    private static PdfGrid Pivot(TileView view)
    {
        var pivot = view.Pivot;
        var many = pivot.Measures.Count;
        var label = new PdfCell(string.Join(" › ", pivot.Rows.Select(Cells.Heading)));
        var names = Enumerable.Range(0, pivot.Columns.Count + 1).SelectMany(_ => pivot.Measures.Select(x => new PdfCell(x.Name, true)));
        List<PdfLine> heads = pivot.Column is not { } across ? [new PdfLine([label, .. names])]
            : [new PdfLine([label, .. pivot.Columns.Select(x => new PdfCell(Cells.Key(x, across.Grain), true, Span: many)), new PdfCell(T("Explore.Total"), true, Span: many)]), .. many > 1 ? [new PdfLine([new PdfCell(""), .. names])] : Array.Empty<PdfLine>()];
        var lines = pivot.Lines.Select(x => new PdfLine([new PdfCell(Cells.Key(x.Keys[^1], pivot.Rows[x.Keys.Count - 1].Grain), Indent: (x.Keys.Count - 1) * 10), .. Numbers(x)], x.Keys.Count < pivot.Rows.Count)).ToList();
        return new PdfGrid(heads, lines, pivot.Total is { } total ? new PdfLine([new PdfCell(T("Explore.Total")), .. Numbers(total)], true) : null, 1, many);

        IEnumerable<PdfCell> Numbers(PivotLine line) => line.Cells.SelectMany(x => x.Select((y, i) => new PdfCell(y is null ? "" : TileView.Text(pivot.Measures[i], y), true))).Concat(line.Whole.Select((x, i) => new PdfCell(TileView.Text(pivot.Measures[i], x), true)));
    }

    /// <summary>How strong the colour of each step is, as in css/board.css.</summary>
    private static readonly double[] Steps = [0, 0.08, 0.17, 0.27, 0.38, 0.5, 0.63, 0.78];

    private static PdfGrid Heat(TileView view)
    {
        var (columns, lines) = view.Heat();
        return new PdfGrid([new PdfLine([new PdfCell(""), .. columns.Select(x => new PdfCell(x, true))])],
            [.. lines.Select(x => new PdfLine([new PdfCell(x.Text), .. x.Cells.Select(y => new PdfCell(y.Text, true, Back: PdfInk.Mix(PdfInk.Accent, PdfInk.Card, Steps[Math.Clamp(y.Heat, 0, Steps.Length - 1)])))]))], null, 1);
    }

    private static PdfGrid Behind(TileView view)
    {
        var (heads, lines) = view.Behind();
        return new PdfGrid([new PdfLine([.. heads.Select((x, i) => new PdfCell(x, i > 0))])], [.. lines.Select(x => new PdfLine([new PdfCell(x.Text), .. x.Cells.Select(y => new PdfCell(y, true))]))], null, 1);
    }

    private static string T(string key, params object?[] values) => PageTexts.Get(key, values);
}
