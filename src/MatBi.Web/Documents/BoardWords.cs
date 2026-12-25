using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Dashboards;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Documents;

/// <summary>The numbers of a dashboard as texts, for the summary: what a person reads on the tiles and nothing besides.</summary>
public static class BoardWords
{
    private const int MostTiles = 15, MostLines = 40, MostColumns = 14;

    public static SummaryInput Of(PrintedBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        var sheets = board.Pages.SelectMany(page => page.Tiles.Where(x => x.Problem is null && x.Data is { Result: not null } or { Pivot: not null }).Select(x => (Page: page, Tile: x))).Take(MostTiles).Select(x =>
        {
            var view = new TileView(x.Tile.Tile, x.Tile.Data!.Names, new TilePlace("", null), x.Tile.Data);
            var sheet = TileSheet.Of(view);
            var columns = sheet.Columns.Take(MostColumns).ToList();
            var rows = sheet.Rows.Take(MostLines).Select(row => (IReadOnlyList<string>)[.. columns.Select((column, i) => Cell(column, row[i]))]).ToList();
            if (sheet.Total is { } total)
            {
                rows.Add([.. columns.Select((column, i) => total[i] is null && column.Measure is null ? "" : Cell(column, total[i]))]);
            }

            return new SummarySheet(view.Sub is { } sub ? $"{view.Name} ({sub})" : view.Name, [.. columns.Select(y => y.Name)], rows, sheet.Cut || sheet.Rows.Count > MostLines || sheet.Columns.Count > MostColumns);
        }).ToList();
        var chosen = BoardTexts.Chosen(board.Document, board.Pages[0].Page, board.Pages[0].State, board.Names, board.Today).Select(x => $"{x.Name}: {x.Text}");
        return new SummaryInput(board.Name, string.Join(" · ", chosen), sheets);
    }

    private static string Cell(SheetColumn column, object? value) => column.Measure is { } measure && value is not string ? Cells.Number(measure, value) : Cells.Key(value, column.Grain);
}
