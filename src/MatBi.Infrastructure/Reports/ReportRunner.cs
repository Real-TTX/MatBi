using System.Globalization;
using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Reports;
using MatBi.Infrastructure.Ai;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Instance;
using MatBi.Infrastructure.Loading;
using MatBi.Infrastructure.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBi.Infrastructure.Reports;

/// <param name="Summary">The numbers in words. Null: nobody asked for them, or there are none.</param>
/// <param name="Reader">Whose rights the numbers are of, for the foot of the PDF.</param>
public sealed record PaperOrder(bool Pdf, bool Excel, bool Figures, string? Summary, string Reader, bool Csv = false);

/// <param name="Lead">What stands on top of the mail: from when the numbers are and which filters hold.</param>
/// <param name="Html">The key figures, safe to put into a mail.</param>
public sealed record ReportPaper(string Lead, string Plain, string Html, byte[]? Pdf);

/// <summary>Draws a dashboard that was read, in the language of the current culture. Words and pictures belong to the web project.</summary>
public interface IReportPainter
{
    /// <summary>The numbers for the summary.</summary>
    SummaryInput Numbers(PrintedBoard board);

    ReportPaper Paint(PrintedBoard board, PaperOrder order);

    /// <summary>The tiles as an Excel file.</summary>
    byte[] Workbook(PrintedBoard board);

    /// <summary>The tiles as CSV: one file, or a ZIP when there is more than one.</summary>
    (string Ending, byte[] Bytes) Tables(PrintedBoard board);
}

/// <summary>Sends a report: reads the dashboard for each recipient with their own rights, draws it and puts the mail into the queue.</summary>
public sealed class ReportRunner(
    MatBiDbContext db, DashboardService dashboards, PrintService print, LinkService links, AudienceService audience, InstanceService instance, MailQueue mails, IReportPainter painter, ModelAi ai, IServiceProvider services, TimeProvider clock, ILogger<ReportRunner> log)
{
    private readonly DriveClient drive = services.GetRequiredService<DriveClient>();
    private static readonly Action<ILogger, long, Exception?> Broke = LoggerMessage.Define<long>(LogLevel.Error, new EventId(1, "ReportFailed"), "The report run {Run} could not be written for one recipient.");

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    internal async Task<long> BeginAsync(long report, long? onlyTo, bool onlyDrive, CancellationToken cancel)
    {
        var run = new ReportRun { ReportId = report, State = RunState.Running, OnlyToId = onlyTo, OnlyDrive = onlyDrive, StartedAt = Now };
        db.ReportRuns.Add(run);
        await db.SaveChangesAsync(cancel);
        return run.Id;
    }

    /// <summary>Who gets this run. Checks first what is wrong for all of them.</summary>
    /// <exception cref="RuleException">The report cannot go out as it is.</exception>
    internal async Task<IReadOnlyList<Reader>> ReadersAsync(long id, CancellationToken cancel)
    {
        var run = await LoadAsync(id, cancel);
        var report = run.Report!;
        var stores = run.OnlyToId is null && report.DrivePath is not null;
        if (!mails.CanSend && !stores)
        {
            throw new RuleException("Report.MailOff");
        }

        var document = await db.Dashboards.Where(x => x.Id == report.DashboardId && x.Published != null).Select(x => x.Versions.Single(v => v.Number == x.Published).Document).SingleOrDefaultAsync(cancel)
            ?? throw new RuleException("Report.NotPublished");
        if (report.Page is not null && !document.Pages.Any(x => x.Id == report.Page))
        {
            throw new RuleException("Report.PageGone");
        }

        try
        {
            BoardState.Read(document, document.Pages[0], report.Fields);
        }
        catch (RuleException)
        {
            throw new RuleException("Report.FilterGone"); // without the filter it would show more than it was set up for
        }

        IReadOnlyList<Reader> readers = run.OnlyDrive || !mails.CanSend ? [] : run.OnlyToId is not { } only ? await audience.ReadersAsync(report.Audience, report.Owner?.Language ?? Languages.German, cancel)
            : await audience.ReaderAsync(only, cancel) is { } one ? [one] : [];
        return readers.Count > 0 || stores ? readers : throw new RuleException("Report.Nobody");
    }

    /// <summary>Stores the files in MatDrive when the report is set up for it: with the numbers of the person whose drive it is, and nobody else's. It is one more line in the history.</summary>
    internal async Task StoreAsync(long id, CancellationToken cancel)
    {
        var run = await LoadAsync(id, cancel);
        var report = run.Report!;
        if (run.OnlyToId is not null || report.DrivePath is null)
        {
            return;
        }

        var line = new ReportDelivery { ReportRunId = id, Name = DriveClient.Name + ": " + (report.DrivePath.Length > 200 ? report.DrivePath[..200] : report.DrivePath), At = Now, State = DeliveryState.Sent };
        try
        {
            var place = await drive.PlaceAsync(report.DriveLinkId, cancel);
            var owner = await db.DriveLinks.Where(x => x.Id == report.DriveLinkId).Select(x => x.Account!).SingleAsync(cancel);
            line.Email = owner.Email;
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(owner.Language); // holds until this method is through
            var content = await dashboards.ContentAsync(new Person(owner.Id, owner.Name, owner.Email, owner.Language, owner.Role), report.WorkspaceId, report.DashboardId, cancel: cancel);
            foreach (var (name, bytes) in await FilesAsync(report, content, owner.Name, cancel))
            {
                await drive.UploadAsync(place, report.DriveFolder, name, bytes, cancel);
            }
        }
        catch (Exception ex) when (ex is NotFoundException or ForbiddenException)
        {
            (line.State, line.Error) = (DeliveryState.Skipped, "Report.NoAccess");
        }
        catch (RuleException ex)
        {
            (line.State, line.Error) = (DeliveryState.Failed, ex.Kept);
        }
        catch (HttpRequestException)
        {
            (line.State, line.Error) = (DeliveryState.Failed, "Load.NoAnswer");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Broke(log, id, ex);
            (line.State, line.Error) = (DeliveryState.Failed, "Load.Unexpected");
        }

        db.ReportDeliveries.Add(line);
        await db.SaveChangesAsync(cancel);
    }

    private async Task<IReadOnlyList<(string Name, byte[] Bytes)>> FilesAsync(Report report, DashboardContent content, string reader, CancellationToken cancel)
    {
        var files = new List<(string, byte[])>();
        if (report.Pdf)
        {
            var board = await print.ReadAsync(content, report.Page, [.. report.Fields], cancel: cancel);
            files.Add((FileNames.Of("pdf", board.Today, report.Name), painter.Paint(board, new PaperOrder(true, false, false, null, reader)).Pdf!));
        }

        if (report.Excel || report.Csv)
        {
            files.AddRange(Tables(report, await print.ReadAsync(content, report.Page, [.. report.Fields], most: PrintService.LinesInFile, cancel: cancel)));
        }

        return files;
    }

    private IEnumerable<(string Name, byte[] Bytes)> Tables(Report report, PrintedBoard board)
    {
        if (report.Excel)
        {
            yield return (FileNames.Of("xlsx", board.Today, report.Name), painter.Workbook(board));
        }

        if (report.Csv)
        {
            var (ending, bytes) = painter.Tables(board);
            yield return (FileNames.Of(ending, board.Today, report.Name), bytes);
        }
    }

    /// <summary>One recipient. What becomes of it stands in the history.</summary>
    /// <param name="summaries">What the AI has written in this run already: whoever sees the same numbers gets the same words.</param>
    internal async Task SendAsync(long id, Reader reader, Dictionary<string, string?> summaries, CancellationToken cancel)
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(reader.Language); // holds until this method is through
        var run = await LoadAsync(id, cancel);
        var line = new ReportDelivery { ReportRunId = id, Name = reader.Name, Email = reader.Email, Outside = reader.Person is null, At = Now };
        try
        {
            await FillAsync(run.Report!, reader, line, summaries, cancel);
        }
        catch (RuleException ex)
        {
            (line.State, line.Error) = (DeliveryState.Failed, ex.Kept);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Broke(log, id, ex);
            (line.State, line.Error) = (DeliveryState.Failed, "Load.Unexpected");
        }

        db.ReportDeliveries.Add(line);
        await db.SaveChangesAsync(cancel);
    }

    /// <summary>Writes the end into the history. The first failure of the plan sends one mail to the owner, the next ones none until a run succeeds again.</summary>
    /// <param name="error">Why nobody got anything.</param>
    internal async Task EndAsync(long id, string? error)
    {
        var run = await db.ReportRuns.IgnoreQueryFilters().Include(x => x.Report!.Owner).Include(x => x.Deliveries).SingleOrDefaultAsync(x => x.Id == id, CancellationToken.None);
        if (run is null)
        {
            return; // deleted meanwhile
        }

        error ??= run.Deliveries.FirstOrDefault(x => x.State == DeliveryState.Failed)?.Error;
        (run.State, run.EndedAt, run.Error) = (error is null ? RunState.Done : RunState.Failed, Now, error);
        var report = run.Report!;
        if (run.OnlyToId is null && error is null)
        {
            report.FailureMailedAt = null;
        }
        else if (run.OnlyToId is null && report.FailureMailedAt is null && mails.CanSend && report.Owner is { Disabled: false } owner)
        {
            report.FailureMailedAt = run.EndedAt;
            var address = await instance.PublicUrlAsync();
            mails.Add(owner.Email, owner.Language, "ReportFailed", address is null ? "" : $"{address}/w/{report.WorkspaceId}/reports/{report.Id}", report.Name, TextCatalog.Get(owner.Language, error!));
        }

        await db.SaveChangesAsync(CancellationToken.None);
    }

    private async Task<ReportRun> LoadAsync(long id, CancellationToken cancel) =>
        await db.ReportRuns.AsNoTracking().Include(x => x.Report!.Owner).SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw new RuleException("Load.Interrupted");

    private async Task FillAsync(Report report, Reader reader, ReportDelivery line, Dictionary<string, string?> summaries, CancellationToken cancel)
    {
        if (reader.Person is null && !await links.AllowedAsync(cancel))
        {
            (line.State, line.Error) = (DeliveryState.Skipped, "Report.LinksOff");
            return;
        }

        DashboardContent content;
        try
        {
            content = reader.Person is { } person ? await dashboards.ContentAsync(person, report.WorkspaceId, report.DashboardId, cancel: cancel)
                : await dashboards.WithoutAccountAsync(report.DashboardId, 0, new LinkRights([]), false, cancel);
        }
        catch (Exception ex) when (ex is NotFoundException or ForbiddenException)
        {
            (line.State, line.Error) = (DeliveryState.Skipped, "Report.NoAccess");
            return;
        }

        var board = await print.ReadAsync(content, report.Page, [.. report.Fields], cancel: cancel);
        var summary = report.Summary ? await SummaryAsync(report, painter.Numbers(board), summaries, cancel) : null;
        if (report.Summary && summary is null)
        {
            line.Error = "Report.NoSummary"; // the mail goes out all the same
        }

        var paper = painter.Paint(board, new PaperOrder(report.Pdf, report.Excel, report.Figures, summary, reader.Name, report.Csv));
        var files = paper.Pdf is null ? new List<MailFile>() : [new MailFile(FileNames.Of("pdf", board.Today, report.Name), paper.Pdf)];
        if (report.Excel || report.Csv)
        {
            files.AddRange(Tables(report, await print.ReadAsync(content, report.Page, [.. report.Fields], most: PrintService.LinesInMail, cancel: cancel)).Select(x => new MailFile(x.Name, x.Bytes)));
        }

        var day = board.Today.ToString("d", CultureInfo.CurrentUICulture);
        var address = reader.Person is null ? null : await instance.PublicUrlAsync(cancel);
        var link = address is null ? "" : $"{address}/w/{report.WorkspaceId}/dashboards/{report.DashboardId}{BoardState.Address(report.Page, report.Fields)}";
        var mail = mails.Add(reader.Email, new MailContent(TextCatalog.Get(reader.Language, "Mail.Report.Subject", report.Name, day), paper.Lead, TextCatalog.Get(reader.Language, "Mail.Report.Button"), link)
        {
            MorePlain = paper.Plain,
            MoreHtml = paper.Html,
        }, files);
        (line.State, mail.ReportDelivery) = (DeliveryState.Waiting, line);
    }

    /// <summary>The numbers of the recipient in words, on the account of whoever has set up the report. Null: there is none, and nothing else depends on it.</summary>
    private async Task<string?> SummaryAsync(Report report, SummaryInput input, Dictionary<string, string?> summaries, CancellationToken cancel)
    {
        if (report.Owner is not { Disabled: false } owner)
        {
            return null;
        }

        var key = CultureInfo.CurrentUICulture.Name + JsonSerializer.Serialize(input);
        if (summaries.TryGetValue(key, out var known))
        {
            return known;
        }

        try
        {
            return summaries[key] = await ai.SummaryAsync(new Person(owner.Id, owner.Name, owner.Email, owner.Language, owner.Role), report.WorkspaceId, input, cancel);
        }
        catch (RuleException)
        {
            return summaries[key] = null;
        }
    }
}
