using System.Net;
using System.Text;
using MatBi.Core.Dashboards;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Reports;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Documents;

/// <summary>Makes the mail of a report out of a dashboard: the key figures as text, everything else as a PDF.</summary>
public sealed class ReportPainter : IReportPainter
{
    private const string Cell = "padding:8px 16px 8px 0;border-bottom:1px solid #e3e3ea;vertical-align:top";

    public SummaryInput Numbers(PrintedBoard board) => BoardWords.Of(board);

    public byte[] Workbook(PrintedBoard board) => BoardBook.Write(board);

    public (string Ending, byte[] Bytes) Tables(PrintedBoard board) => BoardCsv.Write(board);

    public ReportPaper Paint(PrintedBoard board, PaperOrder order)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(order);
        var (plain, html) = (new StringBuilder(), new StringBuilder());
        if (order.Summary is { } summary)
        {
            plain.AppendLine(summary).AppendLine(T("Summary.By")).AppendLine();
            html.Append("<p style=\"padding:12px 16px;border-left:4px solid #6d5df6;background:#f5f4ff\">").Append(Html(summary)).Append("<br><small style=\"color:#666\">").Append(Html(T("Summary.By"))).Append("</small></p>");
        }

        if (order.Figures)
        {
            foreach (var page in board.Pages)
            {
                Figures(board, page, plain, html);
            }
        }

        if (order.Pdf || order.Excel || order.Csv)
        {
            var kinds = new[] { order.Pdf ? "PDF" : null, order.Excel ? "Excel" : null, order.Csv ? "CSV" : null }.OfType<string>().ToList();
            var attached = T("Report.Mail.Files", kinds.Count == 1 ? kinds[0] : $"{string.Join(", ", kinds.SkipLast(1))} {T("Report.Mail.And")} {kinds[^1]}");
            plain.AppendLine(attached);
            html.Append("<p style=\"color:#666\">").Append(Html(attached)).Append("</p>");
        }

        var chosen = BoardTexts.Chosen(board.Document, board.Pages[0].Page, board.Pages[0].State, board.Names, board.Today).Select(x => $"{x.Name}: {x.Text}").ToList();
        var lead = $"{board.Name}, {T("Pdf.At", UiDates.Stamp(board.At))}. {(chosen.Count == 0 ? T("Pdf.NoFilters") : string.Join(" · ", chosen))}.";
        return new ReportPaper(lead, plain.ToString().TrimEnd(), html.ToString(), order.Pdf ? BoardPdf.Write(board, order.Summary, order.Reader) : null);
    }

    private static void Figures(PrintedBoard board, PrintedPage page, StringBuilder plain, StringBuilder html)
    {
        var tiles = page.Tiles.Where(x => ReportService.IsFigure(x.Tile)).Select(x => new TileView(x.Tile, x.Data?.Names ?? board.Names, new TilePlace("", null), x.Data, x.Problem is { } ex ? T(ex.Key, [.. ex.Values]) : null)).ToList();
        if (tiles.Count == 0)
        {
            return;
        }

        if (board.Pages.Count > 1 && page.Page.Name.Length > 0)
        {
            plain.AppendLine(page.Page.Name);
            html.Append("<h3 style=\"margin:16px 0 4px;font-size:15px\">").Append(Html(page.Page.Name)).Append("</h3>");
        }

        html.Append("<table role=\"presentation\" style=\"border-collapse:collapse;margin:8px 0 16px\">");
        foreach (var tile in tiles)
        {
            var value = tile.Problem ?? tile.TextOf(tile.Value);
            var more = tile.Problem is not null ? "" : tile.Tile.Kind == TileKind.Gauge ? tile.Reached is { } reached ? $"{T("Tile.Reached", TileView.Share(reached))} · {T("Tile.Target")}: {tile.TextOf(tile.Data.Target)}" : ""
                : tile.Change is { } change ? $"{change} {T("Tile.Than." + tile.Data.Compare)}" : "";
            var name = tile.Sub is { } sub ? $"{tile.Name} ({sub})" : tile.Name;
            plain.Append(name).Append(": ").Append(value).AppendLine(more.Length > 0 ? $" ({more})" : "");
            html.Append("<tr><td style=\"").Append(Cell).Append(";color:#666\">").Append(Html(name)).Append("</td><td style=\"").Append(Cell).Append(tile.Problem is null ? ";font-size:18px;font-weight:bold;white-space:nowrap" : "").Append("\">").Append(Html(value))
                .Append("</td><td style=\"").Append(Cell).Append(";color:").Append(tile.Problem is not null ? "#666" : tile.Tone switch { "is-good" => "#0f7a4d", "is-bad" => "#b3261e", _ => "#666" }).Append("\">").Append(Html(more)).Append("</td></tr>");
        }

        plain.AppendLine();
        html.Append("</table>");
    }

    private static string Html(string text) => WebUtility.HtmlEncode(text);

    private static string T(string key, params object?[] values) => PageTexts.Get(key, values);
}
