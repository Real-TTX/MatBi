using System.Globalization;
using System.Text;
using MatBi.Core.Dashboards;
using Microsoft.AspNetCore.Html;

namespace MatBi.Web.Infrastructure;

/// <summary>A small drawing of the first page of a dashboard, so that people recognise it in a list. It shows where which kind of tile stands and no numbers.</summary>
public static class BoardSketch
{
    private const double Width = 240, Height = 118, Column = Width / DashboardRules.Columns, Row = 7.4, Gap = 4;

    public static IHtmlContent Of(IReadOnlyList<DashboardTile> tiles)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        var svg = new StringBuilder(FormattableString.Invariant($"<svg class=\"bi-sketch\" viewBox=\"0 0 {Width} {Height}\" preserveAspectRatio=\"xMidYMin slice\" aria-hidden=\"true\" focusable=\"false\">"));
        foreach (var tile in tiles.Where(x => x.Y * Row < Height))
        {
            var (x, y, w, h) = (tile.X * Column + Gap / 2, tile.Y * Row + Gap / 2, tile.W * Column - Gap, tile.H * Row - Gap);
            if (tile.Kind != TileKind.Text)
            {
                svg.Append(CultureInfo.InvariantCulture, $"<rect class=\"is-tile\" x=\"{x:0.#}\" y=\"{y:0.#}\" width=\"{w:0.#}\" height=\"{h:0.#}\" rx=\"3\"/>");
            }

            // the mark stands in the middle of the tile, a little away from its edges
            var (left, top, wide, high) = (x + 6, y + 6, Math.Max(4, w - 12), Math.Max(3, h - 12));
            switch (tile.Kind)
            {
                case TileKind.Number:
                    Bar("is-strong", left, y + h * .3, Math.Min(wide, 26), 5);
                    Bar("is-weak", left, y + h * .3 + 7, Math.Min(wide, 16), 2);
                    break;
                case TileKind.Bar or TileKind.Combo:
                    double[] parts = [.5, .75, .6, 1, .85, .65, .9];
                    var many = Math.Clamp((int)(wide / 9), 3, parts.Length);
                    for (var i = 0; i < many; i++)
                    {
                        if (tile.Lying)
                        {
                            Bar("is-strong", left, top + i * high / many, wide * (1 - i * .12), high / many * .6);
                        }
                        else
                        {
                            Bar("is-strong", left + i * wide / many, top + high * (1 - parts[i]), wide / many * .62, high * parts[i]);
                        }
                    }

                    break;
                case TileKind.Line or TileKind.Scatter:
                    svg.Append(CultureInfo.InvariantCulture, $"<path class=\"is-line\" d=\"M{left:0.#} {top + high * .8:0.#}L{left + wide * .3:0.#} {top + high * .45:0.#}L{left + wide * .55:0.#} {top + high * .6:0.#}L{left + wide:0.#} {top:0.#}\"/>");
                    break;
                case TileKind.Ring or TileKind.Gauge:
                    var size = Math.Min(wide, high) / 2;
                    svg.Append(CultureInfo.InvariantCulture, $"<circle class=\"is-ring\" cx=\"{x + w / 2:0.#}\" cy=\"{y + h / 2:0.#}\" r=\"{Math.Max(2, size - 3):0.#}\"/>");
                    break;
                case TileKind.Text:
                    Bar("is-strong", x, y + 3, Math.Min(w, 40), 4);
                    Bar("is-weak", x, y + 11, Math.Min(w, 60), 2);
                    break;
                default:
                    for (var i = 0; i < Math.Clamp((int)(high / 6), 2, 6); i++)
                    {
                        Bar(i == 0 ? "is-strong" : "is-weak", left, top + i * 6, wide, 2);
                    }

                    break;
            }
        }

        return new HtmlString(svg.Append("</svg>").ToString());

        void Bar(string name, double x, double y, double w, double h) => svg.Append(CultureInfo.InvariantCulture, $"<rect class=\"{name}\" x=\"{x:0.#}\" y=\"{y:0.#}\" width=\"{w:0.#}\" height=\"{h:0.#}\" rx=\"1\"/>");
    }
}
