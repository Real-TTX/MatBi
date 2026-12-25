using System.Linq.Expressions;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Dashboards;
using MatBi.Core.Data;
using MatBi.Core.Reports;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Dashboards;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Mail;
using MatBi.Infrastructure.Sources;
using MatBi.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Reports;

/// <summary>What the form of a report sends.</summary>
/// <param name="Fields">The filters, as the fields of the address.</param>
/// <param name="Who">Keys of <see cref="AccessChoice"/>.</param>
/// <param name="Addresses">Null: the form did not show them, they stay as they are.</param>
public sealed record ReportForm(
    string? Name, string? Page, IReadOnlyDictionary<string, IReadOnlyList<string>> Fields, bool Pdf, bool Excel, bool Figures, bool Summary, Plan Plan, IReadOnlyList<string> Who, IReadOnlyList<string>? Addresses, uint Version,
    bool Csv = false);

/// <param name="Audience">Only when a single report is opened.</param>
public sealed record ReportView(
    long Id, string Name, long DashboardId, string Dashboard, string? Page, IReadOnlyDictionary<string, IReadOnlyList<string>> Fields, bool Pdf, bool Excel, bool Figures, bool Summary, Plan Plan, bool Paused, DateTime? NextRunAt, string? Owner,
    uint Version, ReportRunView? Last)
{
    public IReadOnlyList<AccessChoice> Audience { get; init; } = [];

    public IReadOnlyList<string> Addresses { get; init; } = [];

    /// <summary>Whether the tables go out as CSV too.</summary>
    public bool Csv { get; init; }

    /// <summary>The folder in MatDrive its files are stored in as well, and whose drive that is. Without a person the connection has ended.</summary>
    public (string Path, string? Person)? Drive { get; init; }
}

/// <param name="OnlyTo">The name of whoever had it sent to themselves.</param>
/// <param name="OnlyDrive">It was only stored in MatDrive.</param>
/// <param name="Error">As a sentence.</param>
public sealed record ReportRunView(long Id, RunState State, string? OnlyTo, bool OnlyDrive, DateTime StartedAt, DateTime? EndedAt, string? Error, int Sent, int Waiting, int Skipped, int Failed);

/// <param name="Reason">As a sentence.</param>
public sealed record DeliveryView(string Name, string Email, bool Outside, DeliveryState State, string? Reason, DateTime At);

/// <summary>Reports by mail. Setting one up takes the level to edit in the workspace, addresses without an account the level to manage. What is sent is up to the rights of each recipient.</summary>
public sealed class ReportService(MatBiDbContext db, WorkspaceService workspaces, DashboardService dashboards, LinkService links, AudienceService audience, DriveService drives, MailSettings mail, TimeProvider clock, IServiceProvider services)
{
    private const int MostRuns = 50;
    private static readonly Schedule[] Plans = [Schedule.Daily, Schedule.Weekly, Schedule.Monthly];
    private readonly ReportWorker _worker = (ReportWorker)services.GetService(typeof(ReportWorker))!;

    /// <summary>Whether this installation can send mails at all.</summary>
    public bool CanSend => mail.CanSend;

    /// <summary>The reports of dashboards the person can see.</summary>
    public async Task<IReadOnlyList<ReportView>> ListAsync(Person person, long workspace, CancellationToken cancel = default)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        var seen = (await dashboards.ListAsync(person, workspace, cancel: cancel)).Select(x => x.Id).ToList();
        return [.. (await ViewAsync(person, x => x.WorkspaceId == workspace && seen.Contains(x.DashboardId), cancel)).Select(x => x.View)];
    }

    public async Task<ReportView> OpenAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        await FindAsync(person, workspace, id, cancel);
        var (view, list) = (await ViewAsync(person, x => x.Id == id, cancel)).Single();
        return view with { Audience = await audience.NamesAsync(list, cancel), Addresses = list.Addresses };
    }

    /// <summary>Who can get the reports of a dashboard.</summary>
    public async Task<IReadOnlyList<AccessChoice>> ChoicesAsync(Person person, long workspace, long dashboard, CancellationToken cancel = default)
    {
        await CheckAsync(person, workspace, dashboard, cancel);
        return await audience.ChoicesAsync(person, workspace, dashboard, cancel);
    }

    /// <summary>What a dashboard shows to somebody without an account, for the sentence below such addresses.</summary>
    public Task<LinkScope> OutsideAsync(Person person, long workspace, long dashboard, CancellationToken cancel = default) => links.ScopeAsync(person, workspace, dashboard, new LinkRights([]), false, cancel);

    /// <summary>Makes a report (id 0) or changes one. The dashboard of a report never changes.</summary>
    public async Task<long> SaveAsync(Person person, long workspace, long id, long dashboard, ReportForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(form);
        var place = await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        var report = id == 0 ? new Report { WorkspaceId = workspace, DashboardId = dashboard, OwnerId = person.Id } : await FindAsync(person, workspace, id, cancel);
        var document = await CheckAsync(person, workspace, report.DashboardId, cancel);
        report.Name = AccountService.ReadName(form.Name, most: Limits.Name);
        report.Page = string.IsNullOrEmpty(form.Page) ? null : document.Pages.Any(x => x.Id == form.Page) ? form.Page : throw new RuleException("Rule.Choose", "PageId");
        report.Fields = form.Fields.Where(x => x.Key == "all" || x.Key.StartsWith("f.", StringComparison.Ordinal)).ToDictionary();
        BoardState.Read(document, document.Pages[0], report.Fields);
        (report.Pdf, report.Excel, report.Csv, report.Figures, report.Summary) = (form.Pdf, form.Excel, form.Csv, form.Figures, form.Summary);
        var file = form.Pdf || form.Excel || form.Csv;
        if (!file && !form.Figures && !form.Summary)
        {
            throw new RuleException("Report.Nothing", "Pdf");
        }

        if (!file && report.DrivePath is not null)
        {
            throw new RuleException("Report.DriveNeedsFile", "Pdf");
        }

        if (!file && !form.Summary && !document.Pages.Where(x => report.Page is null || x.Id == report.Page).Any(x => x.Tiles.Any(IsFigure)))
        {
            throw new RuleException("Report.NoFigures", "Pdf");
        }

        report.Plan = ScheduleRules.Check(form.Plan, Plans);
        var to = await audience.CheckAsync(person, workspace, report.DashboardId, form.Who, report.Audience, cancel);
        report.Audience = to with { Addresses = form.Addresses is null ? report.Audience.Addresses : await AddressesAsync(place, form.Addresses, report.Audience.Addresses, cancel) };
        if (report.Audience.IsEmpty && report.DrivePath is null)
        {
            throw new RuleException("Report.Nobody", "Who");
        }

        report.NextRunAt = report.Paused ? null : ScheduleRules.Next(report.Plan, clock.GetUtcNow().UtcDateTime);
        if (id == 0)
        {
            db.Reports.Add(report);
        }
        else
        {
            db.Entry(report).Property(x => x.Version).OriginalValue = form.Version;
        }

        report.Version = form.Version + 1;
        await db.SaveAsync(cancel);
        return report.Id;
    }

    /// <summary>From the next run on the files of the report are also stored in a folder of the person's own MatDrive, with the numbers of that person.</summary>
    /// <param name="folder">Null: nowhere any more.</param>
    /// <exception cref="RuleException">The report has no file, or would go nowhere without the folder.</exception>
    public async Task StoreInAsync(Person person, long workspace, long id, DriveFolder? folder, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        var report = await FindAsync(person, workspace, id, cancel);
        if (folder is not null && !report.Pdf && !report.Excel && !report.Csv)
        {
            throw new RuleException("Report.DriveNeedsFile");
        }

        if (folder is null && report.Audience.IsEmpty)
        {
            throw new RuleException("Report.Nobody");
        }

        var link = folder is null ? null : (long?)((await drives.AccountAsync(person, cancel))?.Id ?? throw new RuleException("Load.Drive.NoLink"));
        (report.DriveLinkId, report.DriveFolder, report.DrivePath) = (link, folder?.Id, folder is null ? null : folder.Path.Length > Limits.Description ? folder.Path[..Limits.Description] : folder.Path);
        report.Version++;
        await db.SaveAsync(cancel);
    }

    /// <summary>A key figure stands in the mail as text.</summary>
    public static bool IsFigure(DashboardTile tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        return tile.Kind is TileKind.Number or TileKind.Gauge;
    }

    public async Task DeleteAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        db.Reports.Remove(await FindAsync(person, workspace, id, cancel));
        await db.SaveAsync(cancel);
    }

    public async Task PauseAsync(Person person, long workspace, long id, bool paused, CancellationToken cancel = default)
    {
        var report = await FindAsync(person, workspace, id, cancel);
        var next = paused ? null : ScheduleRules.Next(report.Plan, clock.GetUtcNow().UtcDateTime);
        await db.Reports.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(y => y.Paused, paused).SetProperty(y => y.NextRunAt, next), cancel);
    }

    /// <summary>Sends it now, only to whoever asks and with their rights.</summary>
    /// <returns>The run in the history.</returns>
    public async Task<long> SendToMeAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        await FindAsync(person, workspace, id, cancel);
        return !CanSend ? throw new RuleException("Report.MailOff") : await StartAsync(id, person.Id, cancel);
    }

    /// <summary>Stores the files in MatDrive now. Nobody gets a mail.</summary>
    /// <returns>The run in the history.</returns>
    public async Task<long> StoreNowAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        var report = await FindAsync(person, workspace, id, cancel);
        return report.DrivePath is null ? throw new NotFoundException() : await StartAsync(id, null, cancel, true);
    }

    private async Task<long> StartAsync(long id, long? onlyTo, CancellationToken cancel, bool onlyDrive = false) =>
        await db.ReportRuns.AnyAsync(x => x.ReportId == id && x.OnlyToId == onlyTo && x.OnlyDrive == onlyDrive && x.State == RunState.Running, cancel) ? throw new RuleException("Report.Running")
            : await _worker.StartAsync(id, onlyTo, cancel, onlyDrive);

    /// <summary>The last runs, the newest first.</summary>
    public async Task<IReadOnlyList<ReportRunView>> RunsAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        await FindAsync(person, workspace, id, cancel);
        return await RunsAsync(person, x => x.ReportId == id, cancel);
    }

    public async Task<(ReportRunView Run, IReadOnlyList<DeliveryView> Lines)> RunAsync(Person person, long workspace, long id, long run, CancellationToken cancel = default)
    {
        await FindAsync(person, workspace, id, cancel);
        var view = (await RunsAsync(person, x => x.ReportId == id && x.Id == run, cancel)).SingleOrDefault() ?? throw new NotFoundException();
        var lines = await db.ReportDeliveries.AsNoTracking().Where(x => x.ReportRunId == run).OrderBy(x => x.Name).ThenBy(x => x.Id).ToListAsync(cancel);
        return (view, [.. lines.Select(x => new DeliveryView(x.Name, x.Email, x.Outside, x.State, x.Error is null ? null : TextCatalog.Get(person.Language, x.Error), x.At))]);
    }

    /// <summary>The published version, which everything in a report is about.</summary>
    private async Task<DashboardDocument> CheckAsync(Person person, long workspace, long dashboard, CancellationToken cancel)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        var content = await dashboards.ContentAsync(person, workspace, dashboard, cancel: cancel);
        return content.Number is null ? throw new RuleException("Report.NotPublished") : content.Document;
    }

    private async Task<IReadOnlyList<string>> AddressesAsync(WorkspaceView place, IReadOnlyList<string> addresses, IReadOnlyList<string> before, CancellationToken cancel)
    {
        var read = addresses.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => EmailAddress.Read(x, "Addresses")).DistinctBy(EmailAddress.Normalize).ToList();
        if (read.Count > Audience.MostAddresses)
        {
            throw new RuleException("Report.TooMany", "Addresses", Audience.MostAddresses);
        }

        if (read.All(x => before.Contains(x)))
        {
            return read;
        }

        return place.Level < WorkspaceLevel.Manage ? throw new ForbiddenException() : await links.AllowedAsync(cancel) ? read : throw new RuleException("Link.Off", "Addresses");
    }

    private async Task<Report> FindAsync(Person person, long workspace, long id, CancellationToken cancel)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        var report = await db.Reports.SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == id, cancel) ?? throw new NotFoundException();
        await dashboards.OpenAsync(person, workspace, report.DashboardId, cancel: cancel);
        return report;
    }

    private async Task<IReadOnlyList<(ReportView View, Audience To)>> ViewAsync(Person person, Expression<Func<Report, bool>> which, CancellationToken cancel)
    {
        var rows = await db.Reports.AsNoTracking().Where(which).OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Select(x => new { Report = x, Dashboard = x.Dashboard!.Name, Owner = x.Owner!.Name, Drive = x.DriveLink!.Account!.Name, Last = x.Runs.OrderByDescending(r => r.Id).Select(r => (long?)r.Id).FirstOrDefault() }).ToListAsync(cancel);
        var last = rows.Select(x => x.Last).OfType<long>().ToList();
        var runs = (await RunsAsync(person, x => last.Contains(x.Id), cancel)).ToDictionary(x => x.Id);
        return [.. rows.Select(x => (new ReportView(x.Report.Id, x.Report.Name, x.Report.DashboardId, x.Dashboard, x.Report.Page, x.Report.Fields, x.Report.Pdf, x.Report.Excel, x.Report.Figures, x.Report.Summary, x.Report.Plan, x.Report.Paused,
            x.Report.NextRunAt, x.Owner, x.Report.Version, x.Last is { } run ? runs.GetValueOrDefault(run) : null) { Csv = x.Report.Csv, Drive = x.Report.DrivePath is { } path ? (path, x.Drive) : null }, x.Report.Audience))];
    }

    private async Task<IReadOnlyList<ReportRunView>> RunsAsync(Person person, Expression<Func<ReportRun, bool>> which, CancellationToken cancel)
    {
        var rows = await db.ReportRuns.AsNoTracking().Where(which).OrderByDescending(x => x.Id).Take(MostRuns).Select(x => new
        {
            Run = x,
            OnlyTo = x.OnlyTo!.Name,
            Sent = x.Deliveries.Count(y => y.State == DeliveryState.Sent),
            Waiting = x.Deliveries.Count(y => y.State == DeliveryState.Waiting),
            Skipped = x.Deliveries.Count(y => y.State == DeliveryState.Skipped),
            Failed = x.Deliveries.Count(y => y.State == DeliveryState.Failed),
        }).ToListAsync(cancel);
        return [.. rows.Select(x => new ReportRunView(x.Run.Id, x.Run.State, x.OnlyTo, x.Run.OnlyDrive, x.Run.StartedAt, x.Run.EndedAt, x.Run.Error is null ? null : TextCatalog.Get(person.Language, x.Run.Error), x.Sent, x.Waiting, x.Skipped, x.Failed))];
    }
}
