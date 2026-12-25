using System.Globalization;
using MatBi.Core.Common;
using MatBi.Web.Infrastructure;
using PdfSharp.Drawing;

namespace MatBi.Web.Documents;

/// <summary>
/// Draws a <see cref="ChartPicture"/> on paper, with the rules js/charts.js has for the screen: the same colours, axes, names and gaps. It is drawn with lines and letters, so it stays sharp in
/// every size and needs no browser on the server.
/// </summary>
internal sealed class PdfChart(PdfPaper paper, ChartPicture picture)
{
    private const double K = PdfPaper.K;
    private static readonly XFont Label = PdfPaper.Font(12 * K), Mark = PdfPaper.Font(11 * K);
    private readonly List<XRect> _written = [];

    private XGraphics Page => paper.Page;

    /// <summary>How many of the bars lying below each other can be told apart in this height.</summary>
    public static int Room(ChartPicture picture, double height)
    {
        ArgumentNullException.ThrowIfNull(picture);
        return (int)((height - 34 * K) / 8.5);
    }

    public void Draw(XRect box)
    {
        switch (picture.Type)
        {
            case "ring":
                Ring(box);
                break;
            case "scatter":
                Scatter(box);
                break;
            default:
                Axes(box);
                break;
        }
    }

    // ---- bars and lines

    private void Axes(XRect box)
    {
        var colours = Colours();
        var (small, narrow) = (box.Height < 220 * K, box.Width < 420 * K);
        var legend = picture.Series.Count > 1 || picture.Series.Any(x => x.Point is not null);
        var top = box.Y + (legend ? Legend(box, picture.Series.Select((x, i) => (x.Name, colours[i]))) + 6 : 8 * K);
        var two = picture.Units.Count > 1;
        if (two)
        {
            for (var i = 0; i < 2; i++)
            {
                paper.Text(paper.Short(picture.Units[i].Name, Label, box.Width / 2 - 8), Label, PdfInk.Muted, i == 0 ? box.X : box.Right, top + 8, i == 0 ? Side.Left : Side.Right);
            }

            top += 14;
        }

        if (picture.Marks && !picture.Lying && !legend)
        {
            top += 8;
        }

        var scales = Enumerable.Range(0, two ? 2 : 1).Select(axis => Scale(axis, small || picture.Lying && narrow ? 3 : 5)).ToList();
        if (picture.Lying)
        {
            Lying(box, top, scales[0], colours);
        }
        else
        {
            Standing(box, top, scales, colours);
        }
    }

    private void Standing(XRect box, double top, List<Axis> scales, List<XColor> colours)
    {
        var count = picture.Labels.Count;
        var left = box.X + scales[0].Ticks.Max(x => paper.Wide(scales[0].Text(x), Label)) + 5;
        var right = box.Right - (scales.Count > 1 ? scales[1].Ticks.Max(x => paper.Wide(scales[1].Text(x), Label)) + 5 : 6 * K);
        var ends = picture.Type == "line" && count > 1; // a line begins at the edge, bars stand in the middle of their place
        var wide = right - left;
        var step = wide / Math.Max(1, ends ? count - 1 : count);
        double At(int i) => ends ? left + i * step : left + (i + 0.5) * step;

        var names = picture.Labels.ToList();
        var turned = !picture.Time && count * 44 * K > wide;
        var bottom = box.Bottom - 12;
        if (turned)
        {
            var most = Math.Min(120 * K, box.Height * 0.4 / 0.643); // slanted, and none of them leaves the picture on the left
            names = [.. names.Select((x, i) => paper.Short(x, Label, Math.Min(most, (At(i) - box.X + 8) / 0.766)))];
            bottom = box.Bottom - names.Max(x => paper.Wide(x, Label)) * 0.643 - 10;
        }

        foreach (var tick in scales[0].Ticks)
        {
            var y = scales[0].Place(tick, bottom, top);
            paper.Line(PdfInk.Line, 0.5, left, y, right, y);
            paper.Text(scales[0].Text(tick), Label, PdfInk.Muted, left - 4, y + 2.6, Side.Right);
        }

        foreach (var tick in scales.Count > 1 ? scales[1].Ticks : [])
        {
            paper.Text(scales[1].Text(tick), Label, PdfInk.Muted, right + 4, scales[1].Place(tick, bottom, top) + 2.6);
        }

        Names(names, turned, At, step, wide, bottom, ends);
        Bars(scales, colours, step, At, (scale, value) => scales[scale].Place(value, bottom, top));
        Lines(scales, colours, At, bottom, top);
    }

    /// <summary>The words below the axis. On a time axis they are counted from the end, as in js/axis.js.</summary>
    private void Names(List<string> names, bool turned, Func<int, double> at, double step, double wide, double bottom, bool ends)
    {
        var widest = names.Count == 0 ? 0 : names.Max(x => paper.Wide(x, Label));
        var needed = ends ? widest * 1.5 + 8 * K : widest + 8 * K;
        var every = picture.Time && names.Count > 1 ? Math.Max(1, (int)Math.Ceiling(needed / Math.Max(0.1, step))) : turned ? Math.Max(1, (int)Math.Ceiling(9 / step)) : 1;
        var free = double.NegativeInfinity;
        for (var i = 0; i < names.Count; i++)
        {
            if (picture.Time && (names.Count - 1 - i) % every != 0 || turned && i % every != 0)
            {
                continue;
            }

            if (turned)
            {
                var state = Page.Save();
                Page.RotateAtTransform(-40, new XPoint(at(i) + 2, bottom + 8));
                paper.Text(names[i], Label, PdfInk.Muted, at(i) + 2, bottom + 8, Side.Right);
                Page.Restore(state);
                continue;
            }

            var text = picture.Time ? names[i] : paper.Short(names[i], Label, Math.Max(64 * K, wide / names.Count - 5));
            var length = paper.Wide(text, Label);
            var last = ends && i == names.Count - 1; // the last one ends at the edge
            var from = last ? at(i) - length + 6 * K : at(i) - length / 2;
            if (from >= free)
            {
                paper.Text(text, Label, PdfInk.Muted, from, bottom + 10);
                free = from + length + 4;
            }
        }
    }

    private void Lying(XRect box, double top, Axis scale, List<XColor> colours)
    {
        var count = picture.Labels.Count;
        var most = Math.Min(170 * K, box.Width * 0.36);
        var left = box.X + picture.Labels.Max(x => Math.Min(most, paper.Wide(paper.Short(x, Label, most), Label))) + 5;
        var (right, bottom) = (box.Right - (picture.Marks ? 56 : 26) * K, box.Bottom - 12);
        foreach (var tick in scale.Ticks)
        {
            var x = scale.Place(tick, left, right);
            paper.Line(PdfInk.Line, 0.5, x, top, x, bottom);
        }

        // the numbers stand side by side as long as they have room
        var free = double.NegativeInfinity;
        foreach (var tick in scale.Ticks)
        {
            var (x, wide) = (scale.Place(tick, left, right), paper.Wide(scale.Text(tick), Label));
            if (x - wide / 2 >= free)
            {
                paper.Text(scale.Text(tick), Label, PdfInk.Muted, x, bottom + 10, Side.Middle);
                free = x + wide / 2 + 4;
            }
        }

        var step = (bottom - top) / Math.Max(1, count);
        for (var i = 0; i < count; i++)
        {
            paper.Text(paper.Short(picture.Labels[i], Label, most), Label, PdfInk.Text, left - 4, top + (i + 0.5) * step + 2.6, Side.Right);
        }

        Bars([scale], colours, step, i => top + (i + 0.5) * step, (_, value) => scale.Place(value, left, right));
    }

    /// <summary>The bars of all series: beside each other, or one on the other when they are stacked. The other period keeps its own place.</summary>
    private void Bars(List<Axis> scales, List<XColor> colours, double step, Func<int, double> at, Func<int, double, double> place)
    {
        var bars = picture.Series.Select((x, i) => (Series: x, Colour: colours[i])).Where(x => picture.Type != "line" && !x.Series.Line).ToList();
        if (bars.Count == 0)
        {
            return;
        }

        var stacks = picture.Stacked ? bars.GroupBy(x => x.Series.Before).Select(x => x.ToList()).ToList() : [.. bars.Select(x => new List<(ChartSeries, XColor)> { x })];
        var (whole, gap) = (step * (picture.Lying ? 0.68 : 0.64), 0.12);
        var thick = Math.Min(46 * K, whole / (stacks.Count + (stacks.Count - 1) * gap));
        var all = thick * (stacks.Count + (stacks.Count - 1) * gap);
        var plain = picture.Series.Count(x => !x.Before);
        for (var s = 0; s < stacks.Count; s++)
        {
            for (var i = 0; i < picture.Labels.Count; i++)
            {
                var from = at(i) - all / 2 + s * thick * (1 + gap);
                var (up, down) = (0m, 0m);
                var outer = stacks[s].FindLastIndex(x => x.Item1.Values[i] is > 0 or < 0);
                for (var part = 0; part < stacks[s].Count; part++)
                {
                    var (series, colour) = stacks[s][part];
                    if (series.Values[i] is not { } value)
                    {
                        continue;
                    }

                    var start = value >= 0 ? up : down;
                    (up, down) = value >= 0 ? (up + value, down) : (up, down + value);
                    if (i == picture.Other && plain == 1)
                    {
                        colour = series.Before ? PdfInk.Mix(PdfInk.Rest, PdfInk.Card, 0.4) : PdfInk.Rest;
                    }

                    if (picture.Chosen is { Count: > 0 } chosen && (!chosen.Contains(i) || picture.ChosenPart is { } only && series.Point != only))
                    {
                        colour = PdfInk.Mix(colour, PdfInk.Card, 0.35);
                    }

                    var axis = Math.Min(series.Axis, scales.Count - 1);
                    var (a, b) = (place(axis, (double)start), place(axis, (double)(start + value)));
                    var bar = picture.Lying ? new XRect(Math.Min(a, b), from, Math.Abs(b - a), thick) : new XRect(from, Math.Min(a, b), thick, Math.Abs(b - a));
                    Bar(bar, colour, part == outer, picture.Lying ? value >= 0 ? 1 : 3 : value >= 0 ? 0 : 2, picture.Stacked);
                    if (picture.Marks && !series.Before)
                    {
                        MarkBar(series.Texts[i], bar, value >= 0);
                    }
                }
            }
        }
    }

    /// <param name="end">The side that is round: 0 above, 1 right, 2 below, 3 left.</param>
    private void Bar(XRect bar, XColor colour, bool round, int end, bool parted)
    {
        if (bar.Width <= 0.05 || bar.Height <= 0.05)
        {
            return;
        }

        var brush = new XSolidBrush(colour);
        var r = Math.Min(4 * K, Math.Min(bar.Width, bar.Height) * 0.3);
        if (!round || r < 0.4)
        {
            Page.DrawRectangle(brush, bar);
        }
        else
        {
            Page.DrawRoundedRectangle(brush, bar, new XSize(2 * r, 2 * r));
            var (w, h) = (bar.Width, bar.Height);
            Page.DrawRectangle(brush, end switch { 0 => new XRect(bar.X, bar.Y + r, w, h - r), 1 => new XRect(bar.X, bar.Y, w - r, h), 2 => new XRect(bar.X, bar.Y, w, h - r), _ => new XRect(bar.X + r, bar.Y, w - r, h) });
        }

        if (parted)
        {
            Page.DrawRectangle(new XPen(PdfInk.Card, 0.5), bar);
        }
    }

    private void MarkBar(string text, XRect bar, bool up)
    {
        var wide = paper.Wide(text, Mark);
        if (picture.Stacked)
        {
            if (wide + 2 <= bar.Width && bar.Height >= 8)
            {
                paper.Text(text, Mark, PdfInk.Card, bar.X + bar.Width / 2, bar.Y + bar.Height / 2 + 2.4, Side.Middle);
            }

            return;
        }

        Beside(text, picture.Lying ? new XRect(up ? bar.Right + 3 : bar.X - 3 - wide, bar.Y + bar.Height / 2 - 4, wide, 8) : new XRect(bar.X + bar.Width / 2 - wide / 2, up ? bar.Y - 9 : bar.Bottom + 1, wide, 8));
    }

    /// <summary>Writes a value unless it would lie on another one.</summary>
    private void Beside(string text, XRect place)
    {
        if (!_written.Any(x => x.IntersectsWith(place)))
        {
            _written.Add(place);
            paper.Text(text, Mark, PdfInk.Text, place.X, place.Bottom - 1.6);
        }
    }

    private void Lines(List<Axis> scales, List<XColor> colours, Func<int, double> at, double bottom, double top)
    {
        var plain = picture.Series.Count(x => !x.Before);
        var sums = new Dictionary<bool, decimal[]>();
        for (var s = 0; s < picture.Series.Count; s++)
        {
            var (series, colour) = (picture.Series[s], colours[s]);
            if (picture.Type != "line" && !series.Line)
            {
                continue;
            }

            var scale = scales[Math.Min(series.Axis, scales.Count - 1)];
            var ground = scale.Place(Math.Max(0, scale.Least), bottom, top);
            var stacked = picture.Stacked && picture.Type == "line";
            var below = sums.TryGetValue(series.Before, out var known) ? known : sums[series.Before] = new decimal[series.Values.Count];
            var run = new List<(double X, double Y, double Below)>();
            var spots = new List<(double X, double Y, bool Lonely)>();
            for (var i = 0; i <= series.Values.Count; i++)
            {
                if (i < series.Values.Count && series.Values[i] is { } value)
                {
                    var from = stacked ? below[i] : 0;
                    var y = scale.Place((double)(from + value), bottom, top);
                    run.Add((at(i), y, stacked && from != 0 ? scale.Place((double)from, bottom, top) : ground));
                    below[i] += stacked ? value : 0;
                    spots.Add((at(i), y, (i == 0 || series.Values[i - 1] is null) && (i == series.Values.Count - 1 || series.Values[i + 1] is null)));
                    if (picture.Marks && !series.Before)
                    {
                        var wide = paper.Wide(series.Texts[i], Mark);
                        Beside(series.Texts[i], new XRect(at(i) - wide / 2, y - 12, wide, 8));
                    }

                    continue;
                }

                Piece(run, series, colour, stacked, plain); // a gap: nothing there is not zero
                run.Clear();
            }

            foreach (var (x, y, lonely) in spots.Where(x => series.Values.Count <= 31 || x.Lonely))
            {
                var r = 3.5 * K;
                Page.DrawEllipse(new XPen(PdfInk.Card, 0.9), new XSolidBrush(colour), x - r, y - r, 2 * r, 2 * r);
            }
        }
    }

    private void Piece(List<(double X, double Y, double Below)> run, ChartSeries series, XColor colour, bool stacked, int plain)
    {
        if (run.Count < 2)
        {
            return;
        }

        if (picture.Area && !series.Before)
        {
            XPoint[] around = [.. run.Select(p => new XPoint(p.X, p.Y)), .. run.AsEnumerable().Reverse().Select(p => new XPoint(p.X, p.Below))];
            Page.DrawPolygon(new XSolidBrush(PdfInk.Thin(colour, stacked ? 0.35 : plain > 1 ? 0.1 : 0.16)), around, XFillMode.Winding);
        }

        var pen = new XPen(colour, 2.25 * K) { LineJoin = XLineJoin.Round, LineCap = XLineCap.Round };
        if (series.Before)
        {
            pen.DashPattern = [2.4, 2];
            pen.LineCap = XLineCap.Flat;
        }

        Page.DrawLines(pen, [.. run.Select(p => new XPoint(p.X, p.Y))]);
    }

    // ---- a ring

    private void Ring(XRect box)
    {
        var series = picture.Series[0];
        var values = series.Values.Select(x => (double)Math.Max(0, x ?? 0)).ToList();
        var total = values.Sum();
        var colours = Colours();
        var beside = box.Width > box.Height * 1.35 && box.Width > 300 * K;
        var size = beside ? Math.Min(box.Height, box.Width * 0.5) : box.Width;
        var names = picture.Labels.Select((x, i) => (x, colours[i])).ToList();
        if (!beside)
        {
            var lines = LegendLines(names, box.Width).Count;
            size = Math.Min(box.Width, box.Height - lines * 13 - 8);
        }

        if (size < 30)
        {
            return;
        }

        var (cx, cy) = beside ? (box.X + size / 2, box.Y + box.Height / 2) : (box.X + box.Width / 2, box.Y + size / 2);
        var (outer, inner) = (size / 2 - 3, (size / 2 - 3) * 0.66);
        var angle = -90.0;
        var apart = values.Count(x => x > 0) > 1 ? 1.2 : 0;
        for (var i = 0; i < values.Count && total > 0; i++)
        {
            var sweep = values[i] / total * 360;
            if (sweep > 0)
            {
                var colour = picture.Chosen is { Count: > 0 } chosen && !chosen.Contains(i) ? PdfInk.Mix(colours[i], PdfInk.Card, 0.35) : colours[i];
                Page.DrawPolygon(new XSolidBrush(colour), Slice(cx, cy, outer, inner, angle + apart / 2, Math.Max(0.3, sweep - apart)), XFillMode.Alternate);
                if (picture.Marks && sweep >= 25)
                {
                    var middle = (angle + sweep / 2) * Math.PI / 180;
                    paper.Text(Percent(values[i] / total), Mark, PdfInk.Card, cx + (outer + inner) / 2 * Math.Cos(middle), cy + (outer + inner) / 2 * Math.Sin(middle) + 2.4, Side.Middle);
                }
            }

            angle += sweep;
        }

        if (picture.Total is { } whole)
        {
            var font = PdfPaper.Font(Math.Clamp(inner * 2.7 / Math.Max(5, whole.Length), 6, 22 * K), true);
            paper.Text(whole, font, PdfInk.Text, cx, cy + (inner > 48 * K ? 1 : 4), Side.Middle);
            if (inner > 48 * K)
            {
                paper.Text(paper.Short(series.Name, Label, inner * 1.6), Label, PdfInk.Muted, cx, cy + 11, Side.Middle);
            }
        }

        if (!beside)
        {
            Legend(new XRect(box.X, box.Y + size + 6, box.Width, box.Height - size - 6), names, true);
            return;
        }

        var (x, high) = (box.X + size + 14, Math.Min(14, box.Height / Math.Max(1, names.Count)));
        var y = cy - high * names.Count / 2;
        for (var i = 0; i < names.Count; i++, y += high)
        {
            Page.DrawRoundedRectangle(new XSolidBrush(names[i].Item2), x, y + high / 2 - 3, 6, 6, 2, 2);
            var share = total > 0 ? Percent(values[i] / total) : "";
            var wide = Math.Min(box.Right - x - 44, 150 * K + 30);
            paper.Text(paper.Short(names[i].x, Label, wide), Label, PdfInk.Text, x + 10, y + high / 2 + 2.6);
            paper.Text(share, Label, PdfInk.Muted, Math.Min(box.Right, x + 10 + wide + 32), y + high / 2 + 2.6, Side.Right);
        }
    }

    /// <summary>A piece of a ring as a polygon fine enough to look round.</summary>
    private static XPoint[] Slice(double cx, double cy, double outer, double inner, double from, double sweep)
    {
        var steps = Math.Max(2, (int)(sweep / 1.5));
        var angles = Enumerable.Range(0, steps + 1).Select(i => (from + sweep * i / steps) * Math.PI / 180).ToList();
        return [.. angles.Select(a => new XPoint(cx + outer * Math.Cos(a), cy + outer * Math.Sin(a))), .. angles.AsEnumerable().Reverse().Select(a => new XPoint(cx + inner * Math.Cos(a), cy + inner * Math.Sin(a)))];
    }

    // ---- a cloud of points

    private void Scatter(XRect box)
    {
        var colours = Colours();
        var many = picture.Series.Count > 1;
        var top = box.Y + (many ? Legend(box, picture.Series.Select((x, i) => (x.Name, colours[i]))) + 6 : 0);
        paper.Text(paper.Short(picture.Units[1].Name, Label, box.Width), Label, PdfInk.Muted, box.X, top + 8);
        top += 16;
        var across = Axis.Of(picture.Across!.OfType<decimal>().Select(x => (double)x), box.Width < 420 * K ? 3 : 5, false, picture.Units[0]);
        var up = Axis.Of(picture.Series.SelectMany(x => x.Values).OfType<decimal>().Select(x => (double)x), box.Height < 220 * K ? 3 : 5, false, picture.Units[1]);
        var left = box.X + up.Ticks.Max(x => paper.Wide(up.Text(x), Label)) + 5;
        var (right, bottom) = (box.Right - 14, box.Bottom - 24);
        foreach (var tick in up.Ticks)
        {
            var y = up.Place(tick, bottom, top);
            paper.Line(PdfInk.Line, 0.5, left, y, right, y);
            paper.Text(up.Text(tick), Label, PdfInk.Muted, left - 4, y + 2.6, Side.Right);
        }

        foreach (var tick in across.Ticks)
        {
            var x = across.Place(tick, left, right);
            paper.Line(PdfInk.Line, 0.5, x, top, x, bottom);
            paper.Text(across.Text(tick), Label, PdfInk.Muted, x, bottom + 10, Side.Middle);
        }

        paper.Text(paper.Short(picture.Units[0].Name, Label, right - left), Label, PdfInk.Muted, (left + right) / 2, box.Bottom - 2, Side.Middle);
        var most = (double)(picture.Sizes?.OfType<decimal>().DefaultIfEmpty().Max() ?? 0);
        for (var s = 0; s < picture.Series.Count; s++)
        {
            for (var i = 0; i < picture.Labels.Count; i++)
            {
                if (picture.Series[s].Values[i] is not { } value || picture.Across![i] is not { } over)
                {
                    continue;
                }

                var r = (most > 0 ? 8 + 30 * Math.Sqrt((double)Math.Max(0, picture.Sizes![i] ?? 0) / most) : 11) * K / 2;
                var (x, y) = (across.Place((double)over, left, right), up.Place((double)value, bottom, top));
                Page.DrawEllipse(new XPen(PdfInk.Card, 0.9), new XSolidBrush(PdfInk.Thin(colours[s], picture.Chosen is { Count: > 0 } chosen && !chosen.Contains(i) ? 0.25 : 0.82)), x - r, y - r, 2 * r, 2 * r);
                if (picture.Marks)
                {
                    var text = paper.Short(picture.Labels[i], Mark, 80);
                    var wide = paper.Wide(text, Mark);
                    Beside(text, new XRect(x - wide / 2, y - r - 9, wide, 8));
                }
            }
        }
    }

    // ---- what they share

    /// <summary>One colour for each series, or for each slice of a ring. The other period is paler, everything else is grey.</summary>
    private List<XColor> Colours()
    {
        var (list, next) = (new List<XColor>(), 0);
        if (picture.Type == "ring")
        {
            return [.. picture.Labels.Select((_, i) => i == picture.Other ? PdfInk.Rest : PdfInk.Series[next++ % PdfInk.Series.Length])];
        }

        var own = PdfInk.Series[0];
        foreach (var series in picture.Series)
        {
            if (!series.Before)
            {
                own = series.Rest ? PdfInk.Rest : PdfInk.Series[next++ % PdfInk.Series.Length];
            }

            list.Add(series.Before ? PdfInk.Mix(own, PdfInk.Card, picture.Type == "line" || series.Line ? 0.55 : 0.4) : own);
        }

        return list;
    }

    /// <summary>The names with their colours above the picture.</summary>
    /// <returns>How high they are.</returns>
    private double Legend(XRect box, IEnumerable<(string Name, XColor Colour)> names, bool middle = false)
    {
        var y = box.Y;
        foreach (var line in LegendLines(names, box.Width))
        {
            var x = middle ? box.X + (box.Width - line.Sum(n => n.Wide)) / 2 : box.X;
            foreach (var (name, colour, wide) in line)
            {
                Page.DrawRoundedRectangle(new XSolidBrush(colour), x, y + 1.5, 6, 6, 2, 2);
                paper.Text(name, Label, PdfInk.Text, x + 9.5, y + 7.5);
                x += wide;
            }

            y += 13;
        }

        return y - box.Y;
    }

    private List<List<(string Name, XColor Colour, double Wide)>> LegendLines(IEnumerable<(string Name, XColor Colour)> names, double width)
    {
        List<List<(string, XColor, double)>> lines = [[]];
        var used = 0.0;
        foreach (var (name, colour) in names)
        {
            var text = paper.Short(name, Label, Math.Min(width - 14, 150));
            var wide = paper.Wide(text, Label) + 20;
            if (used + wide > width + 10 && lines[^1].Count > 0)
            {
                lines.Add([]);
                used = 0;
            }

            lines[^1].Add((text, colour, wide));
            used += wide;
        }

        return lines;
    }

    private Axis Scale(int axis, int parts)
    {
        var series = picture.Series.Where(x => Math.Min(x.Axis, Math.Max(0, picture.Units.Count - 1)) == axis).ToList();
        var values = series.Where(x => !Stacks(x)).SelectMany(x => x.Values).OfType<decimal>().Select(x => (double)x).ToList();
        foreach (var stack in series.Where(Stacks).GroupBy(x => x.Before))
        {
            for (var i = 0; i < picture.Labels.Count; i++)
            {
                values.Add(stack.Sum(x => (double)Math.Max(0, x.Values[i] ?? 0)));
                values.Add(stack.Sum(x => (double)Math.Min(0, x.Values[i] ?? 0)));
            }
        }

        return Axis.Of(values, parts, true, picture.Units.Count > axis ? picture.Units[axis] : null);

        bool Stacks(ChartSeries one) => picture.Stacked && (picture.Type == "line" || !one.Line);
    }

    private static string Percent(double share) => (share * 100).ToString("0.#", Cells.Culture) + NumberFormatter.PercentSign(Cells.Culture);

    /// <summary>An axis with round numbers.</summary>
    private sealed record Axis(double Least, double Most, IReadOnlyList<double> Ticks, ChartUnit? Unit)
    {
        /// <param name="zero">Whether it always begins at 0.</param>
        public static Axis Of(IEnumerable<double> values, int parts, bool zero, ChartUnit? unit)
        {
            var all = values.Concat(zero ? [0.0] : []).DefaultIfEmpty().ToList();
            var (least, most) = (all.Min(), all.Max());
            if (most - least < 1e-9)
            {
                (least, most) = zero || least == 0 ? (Math.Min(0, least), Math.Max(1, most)) : (least - Math.Abs(least) * 0.1, most + Math.Abs(most) * 0.1);
            }

            var step = Nice((most - least) / parts);
            var (from, to) = ((int)Math.Floor(least / step + 1e-9), (int)Math.Ceiling(most / step - 1e-9));
            return new Axis(from * step, to * step, [.. Enumerable.Range(from, to - from + 1).Select(x => x * step)], unit);
        }

        public double Place(double value, double from, double to) => from + (value - Least) / (Most - Least) * (to - from);

        public string Text(double value) => ChartNumbers.Text((decimal)Math.Round(value, 9), Unit?.Percent == true, Cells.Culture);

        private static double Nice(double step)
        {
            var power = Math.Pow(10, Math.Floor(Math.Log10(step)));
            return (step / power) switch { < 1.5 => 1, < 2.5 => 2, < 4 => 3, < 7 => 5, _ => 10 } * power;
        }
    }
}

/// <summary>The numbers beside an axis: short, as the browser writes them.</summary>
internal static class ChartNumbers
{
    public static string Text(decimal value, bool percent, CultureInfo culture)
    {
        if (percent)
        {
            return (value * 100).ToString("#,##0.#", culture) + NumberFormatter.PercentSign(culture);
        }

        var german = culture.TwoLetterISOLanguageName == "de";
        return Math.Abs(value) switch
        {
            >= 1_000_000_000 => (value / 1_000_000_000).ToString("#,##0.##", culture) + (german ? " Mrd." : "B"),
            >= 1_000_000 => (value / 1_000_000).ToString("#,##0.##", culture) + (german ? " Mio." : "M"),
            >= 10_000 when !german => (value / 1_000).ToString("#,##0.##", culture) + "K",
            _ => value.ToString("#,##0.##", culture),
        };
    }
}
