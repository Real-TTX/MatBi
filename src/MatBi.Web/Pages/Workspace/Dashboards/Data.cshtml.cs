using System.Globalization;
using MatBi.Core.Dashboards;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Dashboards;
using MatBi.Web.Documents;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Dashboards;

/// <summary>The tiles of a dashboard for somebody who is signed in, also as files to take away. A link has none of those.</summary>
[NeedsDashboard(WorkspaceLevel.View)]
public sealed class DataModel(DashboardService dashboards, TileService tiles, PrintService print, ModelAi ai, ILogger<DataModel> log) : BoardDataPage(dashboards, tiles, log)
{
    private readonly DashboardService _dashboards = dashboards;
    private readonly TileService _tiles = tiles;

    public Task<IActionResult> OnGetCsvAsync(string? tile) => SheetAsync(tile, (_, _, sheet) => File(CsvFile.Write(sheet), CsvFile.Type), "csv");

    public Task<IActionResult> OnGetExcelAsync(string? tile) => SheetAsync(tile, (content, view, sheet) => File(ExcelFile.Write([(view.Name, sheet)], About(content, view)), ExcelFile.Type), "xlsx");

    /// <summary>One page of the dashboard or all of them.</summary>
    /// <param name="p">The page that is shown: what was clicked holds on it.</param>
    /// <param name="pages">"all" for the whole dashboard.</param>
    public async Task<IActionResult> OnGetPdfAsync(string? p, string? pages)
    {
        var all = pages == "all";
        return await FileAsync(async content =>
        {
            var page = content.Document.Pages.FirstOrDefault(x => x.Id == p) ?? content.Document.Pages[0];
            var file = File(BoardPdf.Write(await print.ReadAsync(content, all ? null : page.Id, Asked(null).Fields, page.Id, cancel: Ct)), BoardPdf.Type);
            file.FileDownloadName = FileNames.Of("pdf", UiDates.Today, content.Dashboard.Name, all ? "" : page.Name);
            return file;
        });
    }

    /// <summary>All pages as one Excel file.</summary>
    /// <param name="p">The page that is shown: what was clicked holds on it.</param>
    public Task<IActionResult> OnGetBookAsync(string? p) => FileAsync(async content =>
    {
        var page = content.Document.Pages.FirstOrDefault(x => x.Id == p) ?? content.Document.Pages[0];
        var file = File(BoardBook.Write(await print.ReadAsync(content, null, Asked(null).Fields, page.Id, PrintService.LinesInFile, Ct)), ExcelFile.Type);
        file.FileDownloadName = FileNames.Of("xlsx", UiDates.Today, content.Dashboard.Name);
        return file;
    });

    /// <summary>The page that is shown in a few sentences. Only the text comes back.</summary>
    public Task<IActionResult> OnPostSummaryAsync(string? p) => AnswerAsync(async content =>
    {
        var page = content.Document.Pages.FirstOrDefault(x => x.Id == p) ?? content.Document.Pages[0];
        var board = await print.ReadAsync(content, page.Id, Asked(null).Fields, page.Id, cancel: Ct);
        return Content(await ai.SummaryAsync(Visitor.Person!, content.Dashboard.Workspace, BoardWords.Of(board), Ct));
    });

    private Task<IActionResult> SheetAsync(string? tile, Func<DashboardContent, TileView, TileSheet, FileContentResult> write, string ending) => FileAsync(async content =>
    {
        var one = content.Document.Tiles.FirstOrDefault(x => x.Id == tile && DashboardRules.Shape(x.Kind).Asks) ?? throw new NotFoundException();
        var data = await _tiles.TileAsync(content, Asked(tile) with { Lines = PrintService.LinesInFile }, Ct);
        var view = new TileView(one, data.Names, new TilePlace("", null), data);
        var file = write(content, view, TileSheet.Of(view));
        file.FileDownloadName = FileNames.Of(ending, UiDates.Today, content.Dashboard.Name, view.Name);
        return file;
    });

    private Task<IActionResult> FileAsync(Func<DashboardContent, Task<FileContentResult>> write) => AnswerAsync(async content => await write(content));

    /// <summary>What goes wrong comes back as a sentence the script shows.</summary>
    private async Task<IActionResult> AnswerAsync(Func<DashboardContent, Task<IActionResult>> write)
    {
        try
        {
            return await write(await ContentAsync());
        }
        catch (RuleException ex)
        {
            return new ContentResult { Content = T(ex.Key, [.. ex.Values]), StatusCode = StatusCodes.Status400BadRequest };
        }
        catch (ConflictException)
        {
            return StatusCode(StatusCodes.Status205ResetContent);
        }
    }

    /// <summary>Where the numbers come from, for the second sheet.</summary>
    private List<(string, string)> About(DashboardContent content, TileView view)
    {
        var page = content.Document.Pages.First(x => x.Tiles.Contains(view.Tile));
        var state = BoardState.Read(content.Document, page, Asked(null).Fields);
        return
        [
            (T("File.About.Board"), content.Dashboard.Name), (T("File.About.Tile"), view.Name), .. BoardTexts.Chosen(content.Document, page, state, view.Data.Names, DateOnly.FromDateTime(UiDates.Local(DateTime.UtcNow))),
            .. view.Sub is { } own ? [(T("Explore.Period"), own)] : Array.Empty<(string, string)>(), (T("File.About.At"), UiDates.Stamp(DateTime.UtcNow)),
        ];
    }

    protected override bool Files => true;

    protected override string Home => DashboardPlace.At(Visitor.Dashboard!);

    protected override Task<DashboardContent> ContentAsync() => _dashboards.ContentAsync(Visitor.Person!, Visitor.Dashboard!.Workspace, Visitor.Dashboard.Id, Version, Ct);
}
