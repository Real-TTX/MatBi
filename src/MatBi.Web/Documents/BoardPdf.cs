using System.Globalization;
using System.Text.RegularExpressions;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Dashboards;
using MatBi.Web.Infrastructure;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace MatBi.Web.Documents;

/// <summary>
/// A dashboard on paper: A4 across, the tiles where they stand on the screen. What does not fit into its tile stands there as far as it goes and again, whole, behind the tiles, with its head on
/// every page. Everything is drawn in the program, so a report needs no window and no browser.
/// </summary>
public sealed partial class BoardPdf
{
    public const string Type = "application/pdf";
    private const double Wide = 841.89, High = 595.28, Margin = 34;
    private const double Inner = Wide - 2 * Margin, Bottom = High - 34;
    private const double Gap = 9, Step = (Inner + Gap) / 12, Unit = 56 * PdfPaper.K;

    private readonly PrintedBoard _board;
    private readonly string? _summary, _reader;
    private readonly PdfDocument _document = new();
    private readonly List<(PdfPage Page, Action<PdfPaper> Write)> _later = [];
    private PrintedPage _sheet = null!;
    private XGraphics? _open;
    private PdfPaper _paper = null!;
    private double _y, _top;

    private BoardPdf(PrintedBoard board, string? summary, string? reader) => (_board, _summary, _reader) = (board, summary, reader);

    /// <param name="summary">Words about the numbers, above the first page.</param>
    /// <param name="reader">Whose rights the numbers were read with, for a report that goes to several people.</param>
    public static byte[] Write(PrintedBoard board, string? summary = null, string? reader = null)
    {
        ArgumentNullException.ThrowIfNull(board);
        PdfFonts.Use();
        return new BoardPdf(board, summary, reader).Draw();
    }

    private byte[] Draw()
    {
        _document.Info.Title = _board.Name;
        _document.Info.Creator = "MatBi";
        _document.Language = PageTexts.Language == Languages.German ? "de-DE" : "en-GB";
        foreach (var sheet in _board.Pages)
        {
            _sheet = sheet;
            Turn(true);
            Sheet();
        }

        _open?.Dispose();
        foreach (var group in _later.GroupBy(x => x.Page))
        {
            using var page = XGraphics.FromPdfPage(group.Key, XGraphicsPdfPageOptions.Append);
            var paper = new PdfPaper(page);
            foreach (var (_, write) in group)
            {
                write(paper);
            }
        }

        for (var i = 0; i < _document.PageCount; i++)
        {
            Foot(_document.Pages[i], i + 1);
        }

        using var file = new MemoryStream();
        _document.Save(file, false);
        return file.ToArray();
    }

    // ---- pages

    private void Turn(bool first)
    {
        _open?.Dispose();
        var page = _document.AddPage();
        (page.Width, page.Height) = (XUnit.FromPoint(Wide), XUnit.FromPoint(High));
        _open = XGraphics.FromPdfPage(page);
        _paper = new PdfPaper(_open);
        _y = Margin;
        var name = SheetName();
        if (!first)
        {
            _paper.Text(_paper.Short(name is null ? _board.Name : $"{_board.Name} · {name}", PdfPaper.Font(9, true), Inner * 0.8), PdfPaper.Font(9, true), PdfInk.Muted, Margin, _y + 8);
            _y += 20;
            _top = _y;
            return;
        }

        var stamp = T("Pdf.At", UiDates.Stamp(_board.At));
        _paper.Text(stamp, PdfPaper.Font(8), PdfInk.Muted, Wide - Margin, _y + 13, Side.Right);
        if (_reader is not null)
        {
            _paper.Text(_paper.Short(T("Pdf.For", _reader), PdfPaper.Font(8), 220), PdfPaper.Font(8), PdfInk.Muted, Wide - Margin, _y + 24, Side.Right);
        }

        _paper.Text(_paper.Short(_board.Name, PdfPaper.Font(18, true), Inner - 230), PdfPaper.Font(18, true), PdfInk.Text, Margin, _y + 15);
        _y += 25;
        if (name is not null)
        {
            _paper.Text(_paper.Short(name, PdfPaper.Font(11, true), Inner - 230), PdfPaper.Font(11, true), PdfInk.Accent, Margin, _y + 8);
            _y += 15;
        }

        foreach (var line in _paper.Wrap(Filters(), PdfPaper.Font(8), Inner - 230, 3))
        {
            _paper.Text(line, PdfPaper.Font(8), PdfInk.Muted, Margin, _y + 7);
            _y += 11;
        }

        _y += 7;
        if (_summary is not null && _document.PageCount == 1)
        {
            Summary(_summary);
        }

        _top = _y;
    }

    private void Summary(string text)
    {
        var font = PdfPaper.Font(9);
        var lines = text.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries).SelectMany(x => _paper.Wrap(x, font, Inner - 24, 12)).Take(16).ToList();
        var high = lines.Count * 12.5 + 28;
        _paper.Page.DrawRoundedRectangle(new XSolidBrush(PdfInk.Mix(PdfInk.Accent, PdfInk.Card, 0.07)), Margin, _y, Inner, high, 8, 8);
        for (var i = 0; i < lines.Count; i++)
        {
            _paper.Text(lines[i], font, PdfInk.Text, Margin + 12, _y + 17 + i * 12.5);
        }

        _paper.Text(T("Summary.By"), PdfPaper.Font(7.5), PdfInk.Muted, Margin + 12, _y + high - 9);
        _y += high + Gap;
    }

    private void Foot(PdfPage page, int number)
    {
        using var open = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
        var (paper, font) = (new PdfPaper(open), PdfPaper.Font(7.5));
        paper.Text("MatBi", PdfPaper.Font(7.5, true), PdfInk.Accent, Margin, High - 20);
        paper.Text(paper.Short(_board.Name, font, 400), font, PdfInk.Muted, Margin + 28, High - 20);
        paper.Text(T("Pdf.Page", number, _document.PageCount), font, PdfInk.Muted, Wide - Margin, High - 20, Side.Right);
    }

    private string? SheetName() => _sheet.Page.Name.Length > 0 ? _sheet.Page.Name : _board.Document.Pages.Count > 1 ? T("Board.Page", _sheet.Place + 1) : null;

    /// <summary>What was chosen, with the days a period stands for today.</summary>
    private string Filters() => BoardTexts.Chosen(_board.Document, _sheet.Page, _sheet.State, _board.Names, _board.Today).Select(x => T("Board.Chip", x.Name, x.Text)).ToList() is { Count: > 0 } words ? string.Join("   ·   ", words) : T("Pdf.NoFilters");

    // ---- the tiles of a page

    /// <summary>Tiles that reach into each other's height stay together; such a band goes to the next page when there is no room for it.</summary>
    private void Sheet()
    {
        var whole = new List<(TileView View, PdfGrid Grid, PdfPage Page, XRect Note)>();
        var bands = new List<List<PrintedTile>>();
        var end = 0;
        foreach (var tile in _sheet.Tiles.OrderBy(x => x.Tile.Y).ThenBy(x => x.Tile.X))
        {
            if (bands.Count == 0 || tile.Tile.Y >= end)
            {
                bands.Add([]);
            }

            bands[^1].Add(tile);
            end = Math.Max(end, tile.Tile.Y + tile.Tile.H);
        }

        foreach (var band in bands)
        {
            if (band is [{ Tile.Kind: TileKind.Table or TileKind.Pivot, Data: not null } alone] && View(alone) is { IsEmpty: false } view)
            {
                Flow(view, PdfGrid.Of(view), true);
                continue;
            }

            Band(band, whole);
        }

        foreach (var (view, grid, page, note) in whole)
        {
            var number = Flow(view, grid, false);
            _later.Add((page, paper => paper.Text(T("Pdf.Whole", number), PdfPaper.Font(6.8), PdfInk.Muted, note.X, note.Y)));
        }
    }

    private void Band(List<PrintedTile> band, List<(TileView, PdfGrid, PdfPage, XRect)> whole)
    {
        var top = band.Min(x => x.Tile.Y);
        var high = (band.Max(x => x.Tile.Y + x.Tile.H) - top) * Unit - Gap;
        var most = Bottom - Margin - 20;
        if (high > most * 2 && band.Count > 1)
        {
            // higher than two pages: one tile after the other
            foreach (var tile in band)
            {
                Band([tile], whole);
            }

            return;
        }

        if (_y + high > Bottom && (_y > Margin + 80 || high <= most))
        {
            // a little too high is made a little lower, else it goes to the next page; under a summary more so, for no page holds nothing but words
            if (high * (_y > _top ? 0.88 : 0.55) > Bottom - _y)
            {
                Turn(false);
            }
        }

        var scale = Math.Min(1, (Bottom - _y) / high);
        foreach (var tile in band)
        {
            var place = new XRect(Margin + tile.Tile.X * Step, _y + (tile.Tile.Y - top) * Unit * scale, tile.Tile.W * Step - Gap, tile.Tile.H * Unit * scale - Gap);
            Tile(tile, place, whole);
        }

        _y += high * scale + Gap;
    }

    private TileView View(PrintedTile tile) => new(tile.Tile, tile.Data?.Names ?? _board.Names, new TilePlace("", null) { Edits = false }, tile.Data, tile.Problem is { } problem ? T(problem.Key, [.. problem.Values]) : null);

    /// <summary>A table over the whole width, as long as it is, with its head on every page.</summary>
    /// <returns>The page it begins on.</returns>
    private int Flow(TileView view, PdfGrid grid, bool own)
    {
        var here = _y + 24 + grid.HeadHeight + (own ? 4 * grid.Height : grid.Whole) <= Bottom;
        if (!here && _y > Margin + 30)
        {
            Turn(false);
        }

        var number = _document.PageCount;
        var wanted = grid.Widths(_paper).Sum();
        var width = own ? Math.Max(view.Tile.W * Step - Gap, Math.Min(Inner, wanted)) : Math.Min(Inner, Math.Max(wanted * 1.25, Inner * 0.5));
        var left = own ? Math.Min(Margin + view.Tile.X * Step, Wide - Margin - width) : Margin;
        const double between = 22;
        var lanes = 1;
        if (grid.Whole > Bottom - _y && wanted * 1.12 < (Inner - between) / 2)
        {
            // a long narrow table stands in columns beside each other, as in a newspaper
            lanes = Math.Min(3, (int)((Inner + between) / (wanted * 1.12 + between)));
            (left, width) = (Margin, (Inner - (lanes - 1) * between) / lanes);
        }

        Heading(view, "");
        foreach (var round in grid.Rounds(grid.Widths(_paper), width))
        {
            var (next, lane, top) = (0, 0, _y);
            while (next < grid.End)
            {
                if (lane == lanes || lane == 0 && _y + grid.HeadHeight + grid.Height * 2 > Bottom)
                {
                    Turn(false);
                    Heading(view, " " + T("Pdf.Again"));
                    (lane, top) = (0, _y);
                }

                (next, var end) = grid.Draw(_paper, left + lane * (width + between), top, width, Bottom, next, round);
                _y = lane == 0 ? end : Math.Max(_y, end);
                lane++;
            }

            _y += 10;
        }

        foreach (var note in Notes(view, true))
        {
            _paper.Text(note, PdfPaper.Font(7), PdfInk.Muted, left, _y);
            _y += 10;
        }

        _y += Gap;
        return number;

        void Heading(TileView one, string more)
        {
            _paper.Text(_paper.Short(one.Name + more, PdfPaper.Font(9.5, true), Inner - left + Margin), PdfPaper.Font(9.5, true), PdfInk.Text, left, _y + 9);
            if (one.Sub is { } sub)
            {
                _paper.Text(sub, PdfPaper.Font(7), PdfInk.Muted, left, _y + 18);
                _y += 9;
            }

            _y += 16;
        }
    }

    private void Tile(PrintedTile printed, XRect place, List<(TileView, PdfGrid, PdfPage, XRect)> whole)
    {
        var (tile, view) = (printed.Tile, View(printed));
        _paper.Card(place);
        var inside = new XRect(place.X + 9, place.Y + 8, place.Width - 18, place.Height - 15);
        if (view.Title is { } title)
        {
            _paper.Text(_paper.Short(title, PdfPaper.Font(9, true), inside.Width), PdfPaper.Font(9, true), PdfInk.Text, inside.X, inside.Y + 8);
            var used = 16.0;
            var sub = view.Problem is null && view.Data.Path.Count > 0 ? string.Join(" › ", view.Path) : view.Sub;
            if (sub is not null)
            {
                _paper.Text(_paper.Short(sub, PdfPaper.Font(7), inside.Width), PdfPaper.Font(7), PdfInk.Muted, inside.X, inside.Y + 17);
                used += 9;
            }

            inside = new XRect(inside.X, inside.Y + used, inside.Width, Math.Max(4, inside.Height - used));
        }

        if (view.Problem is { } problem || view.IsEmpty)
        {
            var lines = _paper.Wrap(view.Problem ?? T("Tile.Nothing"), PdfPaper.Font(8), inside.Width, 4);
            for (var i = 0; i < lines.Count; i++)
            {
                _paper.Text(lines[i], PdfPaper.Font(8), PdfInk.Muted, inside.X + inside.Width / 2, inside.Y + inside.Height / 2 + 3 + (i - (lines.Count - 1) / 2.0) * 10, Side.Middle);
            }

            return;
        }

        var notes = Notes(view, false).ToList();
        foreach (var note in notes)
        {
            _paper.Text(_paper.Short(note, PdfPaper.Font(6.8), inside.Width), PdfPaper.Font(6.8), PdfInk.Muted, inside.X, inside.Bottom - (notes.Count - 1 - notes.IndexOf(note)) * 8.5);
        }

        inside = new XRect(inside.X, inside.Y, inside.Width, Math.Max(4, inside.Height - notes.Count * 9.5));
        switch (tile.Kind)
        {
            case TileKind.Number:
                Number(view, inside);
                break;
            case TileKind.Gauge:
                Gauge(view, inside);
                break;
            case TileKind.Text:
                Text(tile.Text ?? "", inside);
                break;
            case TileKind.Image:
                Image(printed, new XRect(place.X + 4, inside.Y - (view.Title is null ? 4 : 0), place.Width - 8, inside.Height + (view.Title is null ? 11 : 4)));
                break;
            case TileKind.Table or TileKind.Pivot or TileKind.Heat:
                Grid(view, inside, whole);
                break;
            default:
                Chart(view, inside, whole);
                break;
        }
    }

    private static IEnumerable<string> Notes(TileView view, bool whole)
    {
        if (view.Data.Unreached.Count > 0)
        {
            yield return T("Tile.Unreached", string.Join(", ", view.Data.Unreached));
        }

        if (view.Data.Result?.More == true || view.Data.Pivot?.More == true)
        {
            if (view.Tile.Kind != TileKind.Table)
            {
                yield return T("Tile.More");
            }
            else if (whole)
            {
                yield return T("File.Cut", view.Result.Rows.Count.ToString("N0", Cells.Culture));
            }
        }
    }

    private void Grid(TileView view, XRect inside, List<(TileView, PdfGrid, PdfPage, XRect)> whole)
    {
        var grid = PdfGrid.Of(view);
        if (grid.Fits(_paper, inside.Width, inside.Height))
        {
            grid.Draw(_paper, inside.X, inside.Y, inside.Width, inside.Bottom, 0);
            return;
        }

        // as much as there is room for, and all of it behind the tiles
        var round = grid.Rounds(grid.Widths(_paper), inside.Width)[0];
        grid.Draw(_paper, inside.X, inside.Y, inside.Width, inside.Bottom - 10, 0, round);
        whole.Add((view, grid, _document.Pages[^1], new XRect(inside.X, inside.Bottom, 0, 0)));
    }

    private void Chart(TileView view, XRect inside, List<(TileView, PdfGrid, PdfPage, XRect)> whole)
    {
        var picture = view.Picture();
        if (picture.Lying && PdfChart.Room(picture, inside.Height) is var room && picture.Labels.Count > room && room > 0)
        {
            // too many bars to be told apart: the first ones, and all of them as a table behind the tiles
            whole.Add((view, PdfGrid.Of(view), _document.Pages[^1], new XRect(inside.X, inside.Bottom, 0, 0)));
            inside = new XRect(inside.X, inside.Y, inside.Width, inside.Height - 10);
            picture = picture with
            {
                Labels = [.. picture.Labels.Take(room)], Points = picture.Points is null ? null : [.. picture.Points.Take(room)], Series = [.. picture.Series.Select(x => x with { Values = [.. x.Values.Take(room)], Texts = [.. x.Texts.Take(room)] })],
            };
        }

        new PdfChart(_paper, picture).Draw(inside);
    }

    // ---- one number

    private void Number(TileView view, XRect inside)
    {
        var text = view.TextOf(view.Value);
        var size = 30 * PdfPaper.K;
        while (size > 8 && _paper.Wide(text, PdfPaper.Font(size, true)) > inside.Width)
        {
            size -= 0.5;
        }

        var y = inside.Y + size * 0.82 + 1;
        _paper.Text(text, PdfPaper.Font(size, true), PdfInk.Text, inside.X, y);
        y += 13;
        var font = PdfPaper.Font(7.8);
        if (view.Change is { } change)
        {
            var colour = view.Tone switch { "is-good" => PdfInk.Good, "is-bad" => PdfInk.Bad, _ => PdfInk.Muted };
            _paper.Arrow(view.Direction ?? 0, colour, inside.X, y, 5.5);
            _paper.Text(_paper.Short(change + " " + T("Tile.Than." + view.Data.Compare), font, inside.Width - 9), font, colour, inside.X + 9, y);
            if (y + 10 < inside.Bottom)
            {
                y += 10;
                _paper.Text(_paper.Short($"{T("Tile.Before." + view.Data.Compare)}: {view.TextOf(view.Before)}", font, inside.Width), font, PdfInk.Muted, inside.X, y);
            }

            y += 5;
        }
        else if (view.Data.Compare != Compare.None)
        {
            _paper.Text(_paper.Short(T("Tile.NoCompare"), font, inside.Width), font, PdfInk.Muted, inside.X, y);
            y += 5;
        }
        else
        {
            y -= 9;
        }

        var steps = view.Data.Trend?.Rows.Where(x => x.Keys[0] is not null).Select(x => (double)(x.Values[0] as decimal? ?? 0)).ToList();
        if (steps is { Count: > 2 } && inside.Bottom - y > 9)
        {
            var (least, most) = (Math.Min(0, steps.Min()), steps.Max());
            var high = most - least < 1e-9 ? 1 : most - least;
            var points = steps.Select((x, i) => new XPoint(inside.X + inside.Width * i / (steps.Count - 1), inside.Bottom - 1 - (inside.Bottom - 3 - y) * (x - least) / high)).ToList();
            _paper.Page.DrawPolygon(new XSolidBrush(PdfInk.Thin(PdfInk.Accent, 0.12)), [.. points, new XPoint(inside.Right, inside.Bottom), new XPoint(inside.X, inside.Bottom)], XFillMode.Winding);
            _paper.Page.DrawLines(new XPen(PdfInk.Accent, 1.2) { LineJoin = XLineJoin.Round }, [.. points]);
        }
    }

    private void Gauge(TileView view, XRect inside)
    {
        var text = view.TextOf(view.Value);
        var below = view.Reached is null ? 0 : 22;
        var r = Math.Min(inside.Width / 2 - 8, inside.Height - below - 12);
        if (r < 12)
        {
            _paper.Text(text, PdfPaper.Font(11, true), PdfInk.Text, inside.X, inside.Y + 12);
            return;
        }

        var (cx, cy, thick) = (inside.X + inside.Width / 2, inside.Y + r + 6, r * 0.21);
        var round = new XPen(PdfInk.Mix(PdfInk.Muted, PdfInk.Card, 0.14), thick) { LineCap = XLineCap.Round };
        var place = new XRect(cx - r, cy - r, 2 * r, 2 * r);
        _paper.Page.DrawArc(round, place, 180, 180);
        if (view.Arc is { } arc)
        {
            var (value, target) = (double.Parse(arc.Value, CultureInfo.InvariantCulture) * 1.8, double.Parse(arc.Target, CultureInfo.InvariantCulture));
            if (value > 0.5)
            {
                _paper.Page.DrawArc(new XPen(view.Reached >= 1 ? PdfInk.Of(0x0f9d58) : PdfInk.Accent, thick) { LineCap = XLineCap.Round }, place, 180, Math.Min(180, value));
            }

            var angle = (180 + target) * Math.PI / 180;
            _paper.Line(PdfInk.Text, 1.4, cx + (r - thick * 0.9) * Math.Cos(angle), cy + (r - thick * 0.9) * Math.Sin(angle), cx + (r + thick * 0.9) * Math.Cos(angle), cy + (r + thick * 0.9) * Math.Sin(angle));
        }

        var size = Math.Min(r * 0.42, 1.5 * r / (Math.Max(1, text.Length) * 0.58));
        _paper.Text(text, PdfPaper.Font(size, true), PdfInk.Text, cx, cy - 1, Side.Middle);
        if (view.Reached is { } reached)
        {
            _paper.Text(T("Tile.Reached", TileView.Share(reached)), PdfPaper.Font(8, true), view.Reached >= 1 ? PdfInk.Good : PdfInk.Text, cx, cy + 14, Side.Middle);
            _paper.Text($"{T("Tile.Target")}: {view.TextOf(view.Data.Target)}", PdfPaper.Font(7.5), PdfInk.Muted, cx, cy + 24, Side.Middle);
        }
    }

    // ---- words and pictures

    /// <summary>The same few signs as on the page: # and ## for headings, - for a list, **bold**, *italic*, [link](https://…). It gets smaller until all of it fits.</summary>
    private void Text(string text, XRect inside)
    {
        for (var size = 8.7; ; size -= 0.5)
        {
            var y = Lines(text, inside, size, false);
            if (y <= inside.Bottom || size <= 5.5)
            {
                Lines(text, inside, size, true);
                return;
            }
        }
    }

    private double Lines(string text, XRect inside, double size, bool draw)
    {
        var y = inside.Y;
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.Trim();
            var (bigger, item) = (line.StartsWith("## ", StringComparison.Ordinal) ? 1.15 : line.StartsWith("# ", StringComparison.Ordinal) ? 1.4 : 1, line.StartsWith("- ", StringComparison.Ordinal));
            if (line.Length == 0)
            {
                y += size * 0.6;
                continue;
            }

            var (x, left) = (inside.X, inside.X + (item ? 10 : 0));
            var high = size * bigger;
            y += high * 1.35;
            if (draw && item && y <= inside.Bottom + 1)
            {
                _paper.Page.DrawEllipse(new XSolidBrush(PdfInk.Text), inside.X + 2, y - high * 0.42, 2.2, 2.2);
            }

            x = left;
            foreach (var (words, bold, italic, link) in Runs(bigger > 1 ? line.TrimStart('#').Trim() : item ? line[2..] : line))
            {
                var font = PdfPaper.Font(high, bold || bigger > 1, italic);
                foreach (var word in WordsOf().Matches(words).Select(m => m.Value))
                {
                    var wide = _paper.Wide(word.TrimEnd(), font);
                    if (x + wide > inside.Right && x > left)
                    {
                        (x, y) = (left, y + high * 1.35);
                    }

                    if (draw && y <= inside.Bottom + 1)
                    {
                        _paper.Text(word.TrimEnd(), font, link ? PdfInk.Accent : PdfInk.Text, x, y);
                    }

                    x += wide + (word.EndsWith(' ') ? _paper.Wide(" ", font) : 0);
                }
            }
        }

        return y;
    }

    private static IEnumerable<(string Text, bool Bold, bool Italic, bool Link)> Runs(string line)
    {
        var at = 0;
        foreach (Match found in Marked().Matches(line))
        {
            yield return (line[at..found.Index], false, false, false);
            yield return found.Groups[1].Success ? (found.Groups[1].Value, false, false, true) : found.Groups[2].Success ? (found.Groups[2].Value, true, false, false) : (found.Groups[3].Value, false, true, false);
            at = found.Index + found.Length;
        }

        yield return (line[at..], false, false, false);
    }

    private void Image(PrintedTile printed, XRect place)
    {
        XImage? image = null;
        try
        {
            image = printed.Image is null ? null : XImage.FromStream(new MemoryStream(printed.Image));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // a kind of picture paper does not know (GIF, WebP): its words stand there instead
        }

        if (image is null)
        {
            _paper.Text(_paper.Short(printed.Tile.Alt ?? T("Pdf.NoImage"), PdfPaper.Font(8), place.Width - 12), PdfPaper.Font(8), PdfInk.Muted, place.X + place.Width / 2, place.Y + place.Height / 2, Side.Middle);
            return;
        }

        using (image)
        {
            var (wide, high) = (image.PixelWidth, image.PixelHeight);
            var scale = printed.Tile.Cover ? Math.Max(place.Width / wide, place.Height / high) : Math.Min(place.Width / wide, place.Height / high);
            var state = _paper.Page.Save();
            _paper.Page.IntersectClip(place);
            _paper.Page.DrawImage(image, place.X + (place.Width - wide * scale) / 2, place.Y + (place.Height - high * scale) / 2, wide * scale, high * scale);
            _paper.Page.Restore(state);
        }
    }

    private static string T(string key, params object?[] values) => PageTexts.Get(key, values);

    [GeneratedRegex(@"\[([^\[\]]{1,200})\]\(https?://[^\s()]{1,500}\)|\*\*([^*]+)\*\*|(?<![\w*])\*([^*]+)\*(?![\w*])")]
    private static partial Regex Marked();

    [GeneratedRegex(@"\S+\s*|\s+")]
    private static partial Regex WordsOf();
}
