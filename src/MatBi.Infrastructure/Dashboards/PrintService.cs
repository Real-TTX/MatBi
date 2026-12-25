using MatBi.Core;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using Microsoft.Extensions.Logging;

namespace MatBi.Infrastructure.Dashboards;

/// <summary>A tile with its numbers, or with the reason why there are none.</summary>
/// <param name="Problem">Null when everything is fine.</param>
public sealed record PrintedTile(DashboardTile Tile, TileData? Data, RuleException? Problem, byte[]? Image);

/// <param name="Place">Counted from 0.</param>
public sealed record PrintedPage(DashboardPage Page, int Place, BoardState State, IReadOnlyList<PrintedTile> Tiles);

/// <summary>A dashboard with all of its numbers read, ready for paper or a mail.</summary>
/// <param name="Today">The day the periods were counted from.</param>
public sealed record PrintedBoard(string Name, DashboardDocument Document, BoardNames Names, IReadOnlyList<PrintedPage> Pages, DateTime At, DateOnly Today);

/// <summary>Reads a whole dashboard at once, tile by tile through <see cref="TileService"/> and so with the rights of whoever it is for.</summary>
public sealed class PrintService(TileService tiles, DashboardService dashboards, TimeProvider clock, ILogger<PrintService> log)
{
    /// <summary>More lines of a table are not printed, a sentence says so.</summary>
    public const int LinesOnPaper = 2000;

    /// <summary>In a file that hangs on a mail there are fewer than in one somebody takes along, mail servers refuse big ones.</summary>
    internal const int LinesInMail = 10_000;

    /// <summary>And no more than these in a file.</summary>
    public const int LinesInFile = Model.QueryService.MostInFile;

    private static readonly Action<ILogger, string, Exception?> Failed = LoggerMessage.Define<string>(LogLevel.Error, new EventId(1, "PrintFailed"), "The tile {Tile} could not be read for printing.");

    /// <param name="content">Whoever hands it over has checked the access.</param>
    /// <param name="page">Null: all of them.</param>
    /// <param name="fields">The fields of the address. Clicks hold on the page they were made on, filters on all of them.</param>
    /// <param name="most">How many lines of a table are read.</param>
    public async Task<PrintedBoard> ReadAsync(DashboardContent content, string? page, IReadOnlyList<KeyValuePair<string, IReadOnlyList<string>>> fields, string? clicked = null, int most = LinesOnPaper, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(fields);
        var document = content.Document;
        var pages = document.Pages.Select((x, i) => (Page: x, Place: i)).Where(x => page is null || x.Page.Id == page).ToList();
        if (pages.Count == 0)
        {
            throw new NotFoundException();
        }

        var filters = fields.Where(x => x.Key == "all" || x.Key.StartsWith("f.", StringComparison.Ordinal)).ToList();
        var read = new List<PrintedPage>();
        foreach (var one in pages)
        {
            var own = one.Page.Id == (clicked ?? page) ? fields.Where(x => x.Key is not ("s" or "n")).ToList() : filters;
            var state = BoardState.Read(document, one.Page, own);
            var lines = new List<PrintedTile>();
            foreach (var tile in one.Page.Tiles)
            {
                lines.Add(await TileAsync(content, tile, own, most, cancel));
            }

            read.Add(new PrintedPage(one.Page, one.Place, state, lines));
        }

        var now = clock.GetUtcNow().UtcDateTime;
        return new PrintedBoard(content.Dashboard.Name, document, await tiles.NamesAsync(content, cancel), read, now, DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, LocalTime.Zone)));
    }

    internal async Task<PrintedTile> TileAsync(DashboardContent content, DashboardTile tile, IReadOnlyList<KeyValuePair<string, IReadOnlyList<string>>> fields, int most, CancellationToken cancel)
    {
        try
        {
            var data = await tiles.TileAsync(content, new TileRequest(tile.Id, fields) { Lines = most }, cancel);
            return new PrintedTile(tile, data, null, tile.Kind == TileKind.Image ? (await dashboards.ImageAsync(content, tile.Id, cancel)).Item1 : null);
        }
        catch (RuleException ex)
        {
            return new PrintedTile(tile, null, ex, null);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or ForbiddenException or ConflictException))
        {
            Failed(log, tile.Id, ex);
            return new PrintedTile(tile, null, new RuleException("Tile.Failed"), null);
        }
    }
}
