using MatBi.Core.Dashboards;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Reports;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Documents;

/// <summary>A whole dashboard, or a page of it, as an Excel file: the key figures on one sheet, every other tile on its own.</summary>
public static class BoardBook
{
    private static readonly ResultMeasure Percent = new(0, "", NumberFormat.Percent, 1, null);

    public static byte[] Write(PrintedBoard board)
    {
        var (sheets, about, problems) = Sheets(board);
        return ExcelFile.Write(sheets, [.. about, .. problems]);
    }

    /// <summary>The tables of a dashboard, what has to be said about them, and the tiles without numbers with the reason.</summary>
    internal static (IReadOnlyList<(string Name, TileSheet Sheet)> Sheets, IReadOnlyList<(string, string)> About, IReadOnlyList<(string Name, string Why)> Problems) Sheets(PrintedBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        var (figures, sheets, about, problems) = (new List<IReadOnlyList<object?>>(), new List<(string, TileSheet)>(), new List<(string, string)> { (T("File.About.Board"), board.Name) }, new List<(string, string)>());
        if (board.Pages is [{ Page.Name: { Length: > 0 } page }] && board.Document.Pages.Count > 1)
        {
            about.Add((T("Report.Page"), page));
        }

        about.AddRange(BoardTexts.Chosen(board.Document, board.Pages[0].Page, board.Pages[0].State, board.Names, board.Today));
        about.Add((T("File.About.At"), UiDates.Stamp(board.At)));
        foreach (var tile in board.Pages.SelectMany(x => x.Tiles).Where(x => DashboardRules.Shape(x.Tile.Kind).Asks))
        {
            var view = new TileView(tile.Tile, tile.Data?.Names ?? board.Names, new TilePlace("", null), tile.Data, tile.Problem is { } ex ? T(ex.Key, [.. ex.Values]) : null);
            if (view.Problem is { } problem)
            {
                problems.Add((view.Name, problem)); // never a number that is none
            }
            else if (ReportService.IsFigure(tile.Tile))
            {
                figures.Add(Figure(view));
            }
            else
            {
                sheets.Add((view.Name, TileSheet.Of(view)));
            }
        }

        if (figures.Count > 0)
        {
            sheets.Insert(0, (T("Report.Figures.Sheet"), new TileSheet([new(T("Page.Name")), new(T("Explore.Period")), new(T("File.Value")), new(T("File.Compared")), new(T("Explore.Change"))], figures, null, false)));
        }

        return (sheets, about, problems);
    }

    /// <summary>A gauge is compared with its target.</summary>
    private static IReadOnlyList<object?> Figure(TileView view)
    {
        var (gauge, compared) = (view.Tile.Kind == TileKind.Gauge, view.Data.Compare is Compare.PreviousPeriod or Compare.PreviousYear);
        var before = gauge ? view.Data.Target : compared ? view.Result.Rows.FirstOrDefault()?.Compared.ElementAtOrDefault(0) : null;
        return [view.Name, view.Sub, new SheetCell(view.Value, view.Measure), new SheetCell(before, view.Measure), new SheetCell(compared && !gauge ? ResultView.Change(view.Value, before) : null, Percent)];
    }

    private static string T(string key, params object?[] values) => PageTexts.Get(key, values);
}
