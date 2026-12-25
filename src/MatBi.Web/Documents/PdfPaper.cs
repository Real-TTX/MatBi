using System.Text.RegularExpressions;
using PdfSharp.Drawing;
using PdfSharp.Fonts;

namespace MatBi.Web.Documents;

internal enum Side
{
    Left,
    Middle,
    Right,
}

/// <summary>The colours of the light page (css/board.css), so that paper looks like the screen.</summary>
internal static class PdfInk
{
    public static readonly XColor Text = Of(0x1f1e1b), Muted = Of(0x5d5b55), Line = Of(0xe3e4e8), Card = Of(0xffffff), Soft = Of(0xf6f7f9), Accent = Of(0x6d5df6), Good = Of(0x0b7a43), Bad = Of(0xc21f3b), Rest = Of(0xa2a19d);

    public static readonly XColor[] Series = [Of(0x6d5df6), Of(0xcb6428), Of(0x0088a9), Of(0x8a8d3c), Of(0x894162), Of(0xc86a95)];

    public static XColor Of(int rgb) => XColor.FromArgb(rgb >> 16 & 255, rgb >> 8 & 255, rgb & 255);

    public static XColor Mix(XColor a, XColor b, double share) => XColor.FromArgb((int)(a.R * share + b.R * (1 - share)), (int)(a.G * share + b.G * (1 - share)), (int)(a.B * share + b.B * (1 - share)));

    public static XColor Thin(XColor colour, double alpha) => XColor.FromArgb((int)(alpha * 255), colour);
}

/// <summary>The fonts lie in the program: a server without any prints the same as a computer full of them.</summary>
internal sealed class PdfFonts : IFontResolver
{
    private static readonly Lock Gate = new();

    public static void Use()
    {
        lock (Gate)
        {
            GlobalFontSettings.FontResolver ??= new PdfFonts();
        }
    }

    public FontResolverInfo ResolveTypeface(string familyName, bool isBold, bool isItalic) => new(isBold ? "Lato-Bold" : isItalic ? "Lato-Italic" : "Lato-Regular");

    public byte[] GetFont(string faceName)
    {
        using var stream = typeof(PdfFonts).Assembly.GetManifestResourceStream(faceName) ?? throw new InvalidOperationException($"The font {faceName} is missing.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}

/// <summary>Writes on a page. Sizes are points; <see cref="K"/> turns the pixels of the screen into them.</summary>
internal sealed partial class PdfPaper(XGraphics page)
{
    public const double K = 0.62;
    private static readonly XStringFormat Baseline = new() { Alignment = XStringAlignment.Near, LineAlignment = XLineAlignment.BaseLine };

    public XGraphics Page => page;

    public static XFont Font(double size, bool bold = false, bool italic = false) => new("Lato", size, bold ? XFontStyleEx.Bold : italic ? XFontStyleEx.Italic : XFontStyleEx.Regular);

    public double Wide(string text, XFont font) => text.Length == 0 ? 0 : page.MeasureString(text, font).Width;

    /// <summary>The text on one line, ended with dots when there is no room for all of it.</summary>
    public string Short(string text, XFont font, double width)
    {
        text = Blanks().Replace(text, " ").Trim();
        if (text.Length < 400 && Wide(text, font) <= width)
        {
            return text;
        }

        var (least, most) = (0, Math.Min(text.Length, 400));
        while (least < most)
        {
            var half = (least + most + 1) / 2;
            (least, most) = Wide(text[..half].TrimEnd() + "…", font) <= width ? (half, most) : (least, half - 1);
        }

        return least == 0 ? "" : text[..least].TrimEnd() + "…";
    }

    /// <param name="y">Where the letters stand.</param>
    public void Text(string text, XFont font, XColor colour, double x, double y, Side side = Side.Left)
    {
        if (text.Length > 0)
        {
            page.DrawString(text, font, new XSolidBrush(colour), side == Side.Left ? x : x - Wide(text, font) / (side == Side.Right ? 1 : 2), y, Baseline);
        }
    }

    public IReadOnlyList<string> Wrap(string text, XFont font, double width, int most)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in Blanks().Replace(text, " ").Trim().Split(' '))
        {
            var longer = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && Wide(longer, font) > width)
            {
                lines.Add(line);
                line = word;
            }
            else
            {
                line = longer;
            }
        }

        lines.Add(line);
        return lines.Count <= most ? [.. lines.Select(x => Short(x, font, width))] : [.. lines.Take(most - 1), Short(string.Join(' ', lines.Skip(most - 1)), font, width)];
    }

    public void Card(XRect place)
    {
        var round = new XSize(8, 8);
        page.DrawRoundedRectangle(new XPen(PdfInk.Line, 0.6), new XSolidBrush(PdfInk.Card), place, round);
    }

    public void Line(XColor colour, double width, double x1, double y1, double x2, double y2) => page.DrawLine(new XPen(colour, width), x1, y1, x2, y2);

    /// <summary>A small triangle: up, down or, for "the same", to the right. The font has none.</summary>
    public void Arrow(int direction, XColor colour, double x, double y, double size)
    {
        XPoint[] points = direction switch
        {
            > 0 => [new(x, y), new(x + size, y), new(x + size / 2, y - size * 0.8)],
            < 0 => [new(x, y - size * 0.8), new(x + size, y - size * 0.8), new(x + size / 2, y)],
            _ => [new(x, y), new(x, y - size), new(x + size * 0.8, y - size / 2)],
        };
        page.DrawPolygon(new XSolidBrush(colour), points, XFillMode.Winding);
    }

    [GeneratedRegex(@"[\s\p{Cc}]+")]
    private static partial Regex Blanks();
}
