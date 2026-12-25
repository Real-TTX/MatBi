using System.Net;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Data;
using MatBi.Core.Reports;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Imports;
using MatBi.Infrastructure.Loading;
using MatBi.Infrastructure.Reports;
using MatBi.Infrastructure.Sources;
using MatBi.Infrastructure.Tables;
using MatBi.Infrastructure.Workspaces;
using MatBi.Tests.Sharing;
using MatBi.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Loading;

/// <summary>MatDrive: the connection of a person, files and folders as a source, and files that are stored there.</summary>
public sealed class DriveTests(MailApp app) : IClassFixture<MailApp>
{
    private static readonly Plan EveryMorning = new(Schedule.Daily, null, new TimeOnly(7, 0));

    [SkippableFact]
    public async Task A_person_connects_their_own_drive_with_an_approval()
    {
        TestApp.Need();
        var (person, workspace, drive) = await PlaceAsync(false);
        var asked = await DriveAsync(x => x.AskAsync(person, "drive.example/", "bi.example"));
        Assert.Equal(("MatDrive", "DRIV-1234", "https://drive.example/Account/Apps/Link?code=DRIV-1234"), (asked.AppName, asked.Code, asked.Url));
        Assert.Equal(("matbi", $"bi.example #{person.Id}"), ((string?)drive.Said!["app"], (string?)drive.Said["deviceName"]));
        Assert.DoesNotContain("secret-device-code", asked.Ticket, StringComparison.Ordinal);
        Assert.Equal(AppApproval.Waiting, await DriveAsync(x => x.ConnectAsync(person, asked.Ticket)));
        Assert.Null(await DriveAsync(x => x.AccountAsync(person)));
        Assert.Equal("Load.Drive.NoLink", await KeyAsync(() => DriveAsync(x => x.LookAsync(person, null))));

        drive.Approval = "done";
        var other = await app.PersonAsync("Other" + Guid.NewGuid().ToString("N")[..6], AppRole.Creator);
        Assert.Equal(AppApproval.Gone, await DriveAsync(x => x.ConnectAsync(other, asked.Ticket))); // the ticket is only good for the one who asked
        Assert.Equal(AppApproval.Connected, await DriveAsync(x => x.ConnectAsync(person, asked.Ticket)));
        var link = await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().DriveLinks.AsNoTracking().SingleAsync(x => x.AccountId == person.Id));
        Assert.Equal(("https://drive.example", "ada@drive.example", "Ada Drive"), (link.Address, link.Email, link.Name));
        Assert.DoesNotContain(drive.Password!, link.ProtectedSecret, StringComparison.Ordinal);
        Assert.Equal("https://drive.example", await DriveAsync(x => x.UsualAddressAsync())); // offered to the next one

        // nobody looks into the drive of somebody else
        Assert.Equal("Load.Drive.NoLink", await KeyAsync(() => DriveAsync(x => x.LookAsync(other, null))));
        Assert.Equal("Load.Drive.NoLink", await KeyAsync(() => DriveAsync(x => x.StoreAsync(other, null, "x.pdf", [1]))));
        await Assert.ThrowsAsync<NotFoundException>(() => DriveAsync(x => x.ChooseAsync(other, workspace, 0, null, true)));

        // a refusal, an end, and an address where something else lives
        foreach (var (answer, state) in new[] { ("refused", AppApproval.Denied), ("expired", AppApproval.Gone) })
        {
            drive.Approval = answer;
            Assert.Equal(state, await DriveAsync(async x => await x.ConnectAsync(person, (await x.AskAsync(person, FakeDrive.Address, "bi.example")).Ticket)));
        }

        app.Web = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"product\":\"Else\"}") };
        Assert.Equal("Load.Drive.None", await KeyAsync(() => DriveAsync(x => x.AskAsync(person, "https://page.example", "bi.example"))));
        app.Web = null;
        Assert.Equal("Load.Address", await KeyAsync(() => DriveAsync(x => x.AskAsync(person, "http://127.0.0.1:9", "bi.example")))); // the same door as every other address
    }

    [SkippableFact]
    public async Task A_file_is_loaded_again_only_when_it_has_changed()
    {
        TestApp.Need();
        var (person, workspace, drive) = await PlaceAsync();
        var file = drive.File("Umsatz.csv", "Kunde;Betrag\nAnna;10,50\nBert;20,00\n", drive.Folder("Zahlen"));
        var text = drive.File("Bild.png", "x");
        var source = await DriveAsync(x => x.ChooseAsync(person, workspace, 0, file, false));
        var view = await SourcesAsync(x => x.OpenAsync(person, workspace, source));
        Assert.Equal(("Umsatz", SourceKind.Drive, "/Zahlen/Umsatz.csv", "Ada Drive"), (view.Name, view.Kind, view.Settings.FileName, view.Settings.Account));
        Assert.Equal("Rule.FileKind", await KeyAsync(() => DriveAsync(x => x.ChooseAsync(person, workspace, 0, text, false))));

        int Files() => Directory.GetFiles(app.Factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Core.Configuration.MatBiOptions>>().Value.FilesPath).Length;
        var before = Files();
        var import = await ImportAsync(person, workspace, source);
        await RunAsync(import, false);
        Assert.Equal(["Anna|10.50", "Bert|20.00"], await RowsAsync(person, workspace, import));

        // the plan looks, finds nothing new and leaves no line
        await RunAsync(import, true);
        Assert.Single(await RunsAsync(person, workspace, import));
        var downloads = drive.Asked.Count(x => x.EndsWith("/content", StringComparison.Ordinal));
        drive.Change(file, "Kunde;Betrag\nAnna;11,50\n");
        await RunAsync(import, true);
        Assert.Equal(["Anna|11.50"], await RowsAsync(person, workspace, import));
        Assert.Equal(downloads + 1, drive.Asked.Count(x => x.EndsWith("/content", StringComparison.Ordinal)));

        // by hand it is always read, and after a change of the import as well
        await RunAsync(import, false);
        Assert.Equal(3, (await RunsAsync(person, workspace, import)).Count);
        await ImportAsync(person, workspace, source, import);
        await RunAsync(import, true);
        Assert.Equal(4, (await RunsAsync(person, workspace, import)).Count);

        // gone, and the rows of before stay
        drive.Items[file].Trashed = true;
        await RunAsync(import, true);
        Assert.Equal((RunState.Failed, "The file or folder is no longer in MatDrive."), Last(await RunsAsync(person, workspace, import)));
        Assert.Equal(["Anna|11.50"], await RowsAsync(person, workspace, import));
        drive.Items[file].Trashed = false;
        drive.Password = "changed over there";
        await RunAsync(import, true);
        Assert.Equal((RunState.Failed, "MatDrive has ended the access. Connect it again in your account."), Last(await RunsAsync(person, workspace, import)));
        Assert.Equal(before, Files()); // nothing is left lying around
    }

    [SkippableFact]
    public async Task All_files_of_a_folder_are_one_table()
    {
        TestApp.Need();
        var (person, workspace, drive) = await PlaceAsync();
        var folder = drive.Folder("Monate");
        Assert.Equal("Load.Drive.NoFiles", await KeyAsync(() => DriveAsync(x => x.ChooseAsync(person, workspace, 0, folder, true))));
        drive.File("2026-01.csv", "Kunde;Betrag\nAnna;1\n", folder);
        drive.File("2026-02.csv", "Betrag;Kunde;Land\n2;Bert;DE\n", folder);
        drive.File("Notiz.md", "nichts", folder);
        drive.File("alt.csv", "Kunde;Betrag\nAlt;99\n", drive.Folder("Archiv", folder));
        var source = await DriveAsync(x => x.ChooseAsync(person, workspace, 0, folder, true));
        Assert.Null(await SourcesAsync(x => x.PartsAsync(person, workspace, source)));
        var preview = await SourcesAsync(x => x.PreviewAsync(person, workspace, source, new ReadSettings()));
        Assert.Equal(4, preview.Columns.Count);
        var import = await ImportAsync(person, workspace, source);
        await RunAsync(import, false);
        Assert.Equal(["Anna|1||2026-01.csv", "Bert|2|DE|2026-02.csv"], await RowsAsync(person, workspace, import));
        Assert.Equal(["Kunde", "Betrag", "Land", "File"], (await ColumnsAsync(person, workspace, import)).Select(x => x.Name));

        await RunAsync(import, true);
        Assert.Single(await RunsAsync(person, workspace, import));
        drive.File("2026-03.csv", "Kunde;Betrag\nCleo;3\n", folder);
        await RunAsync(import, true);
        Assert.Equal(3, (await RowsAsync(person, workspace, import)).Count);
    }

    [SkippableFact]
    public async Task Without_its_person_a_source_stands_still()
    {
        TestApp.Need();
        var (person, workspace, drive) = await PlaceAsync();
        var source = await DriveAsync(async x => await x.ChooseAsync(person, workspace, 0, drive.File("a.csv", "A;B\n1;2\n"), false));
        var import = await ImportAsync(person, workspace, source);
        var other = await app.PersonAsync("Editor" + Guid.NewGuid().ToString("N")[..6], AppRole.Creator);
        await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().ShareAsync(person, workspace, "p" + other.Id, WorkspaceLevel.Edit));

        // somebody else who edits here may load it and rename it, but only choose from an own drive
        await RunAsync(import, false);
        Assert.Equal(RunState.Done, Last(await RunsAsync(other, workspace, import)).State);
        var view = await SourcesAsync(x => x.OpenAsync(other, workspace, source));
        await SourcesAsync(x => x.SaveAsync(other, workspace, source, new SourceForm("Neu", SourceKind.Drive, new SourceSettings { DriveItem = 1, Url = "http://evil.example" }, null, view.Version)));
        Assert.Equal(("Neu", view.Settings), ((await SourcesAsync(x => x.OpenAsync(person, workspace, source))).Name, (await SourcesAsync(x => x.OpenAsync(person, workspace, source))).Settings));
        Assert.Equal("Load.Drive.NoLink", await KeyAsync(() => DriveAsync(x => x.ChooseAsync(other, workspace, source, view.Settings.DriveItem, false))));
        Assert.Equal("Rule.Choose", await KeyAsync(() => SourcesAsync(x => x.SaveAsync(other, workspace, 0, new SourceForm("Trick", SourceKind.Drive, new SourceSettings { DriveItem = 1 }, null, 0)))));

        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Accounts.Where(x => x.Id == person.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.Disabled, true)));
        await RunAsync(import, true);
        Assert.Equal("The connection with MatDrive no longer exists. Choose the file or folder again.", Last(await RunsAsync(other, workspace, import)).Error);
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Accounts.Where(x => x.Id == person.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.Disabled, false)));
        await RunAsync(import, false);
        Assert.Equal(RunState.Done, Last(await RunsAsync(other, workspace, import)).State);
        await DriveAsync(async x =>
        {
            await x.LeaveAsync(person);
            return 0;
        });
        await RunAsync(import, false);
        Assert.Equal(RunState.Failed, Last(await RunsAsync(person, workspace, import)).State);
    }

    [SkippableFact]
    public async Task A_report_is_stored_with_the_numbers_of_the_one_whose_drive_it_is()
    {
        TestApp.Need();
        var drive = new FakeDrive();
        var board = await SharedBoard.MakeAsync(app);
        app.Web = drive.Answer;
        var editor = await app.PersonAsync("Nord" + Guid.NewGuid().ToString("N")[..6], AppRole.Creator);
        await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().ShareAsync(board.Owner, board.Workspace, "p" + editor.Id, WorkspaceLevel.Edit));
        await board.LimitAsync(editor, "Nord");
        await ConnectAsync(editor, drive);
        var folder = drive.Folder("Berichte");
        var report = await ReportsAsync(x => x.SaveAsync(board.Owner, board.Workspace, 0, board.Id, new ReportForm("Woche", null, new Dictionary<string, IReadOnlyList<string>>(), true, true, false, false, EveryMorning, ["p" + board.Owner.Id], null, 0)));
        await StoreInAsync(editor, folder);

        // whoever may only look by now sees only their rows, in the file as well
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().WorkspaceAccess.Where(x => x.WorkspaceId == board.Workspace && x.AccountId == editor.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.Level, WorkspaceLevel.View)));
        var run = await RunReportAsync(report);

        var lines = (await ReportsAsync(x => x.RunAsync(board.Owner, board.Workspace, report, run))).Lines;
        Assert.Equal(2, lines.Count);
        Assert.Equal(("MatDrive: /Berichte", editor.Email, DeliveryState.Sent), lines.Where(x => x.Name.StartsWith("MatDrive", StringComparison.Ordinal)).Select(x => (x.Name, x.Email, x.State)).Single());
        var pdf = ExportTests.Words(drive.Items.Values.Single(x => x.Name.EndsWith(".pdf", StringComparison.Ordinal)).Bytes!).Words;
        var book = MailApp.Book(drive.Items.Values.Single(x => x.Name.EndsWith(".xlsx", StringComparison.Ordinal)).Bytes!);
        foreach (var text in new[] { pdf, book })
        {
            Assert.True(text.Contains("318", StringComparison.Ordinal), text);
            Assert.DoesNotContain("415", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Süd", text, StringComparison.Ordinal);
        }

        // the next day: a second pair, nothing is written over, and without a mail when that was asked for
        await ReportsAsync(x => x.StoreNowAsync(board.Owner, board.Workspace, report));
        await UntilAsync(() => drive.Items.Count == 5);
        await UntilAsync(async () => (await ReportsAsync(x => x.RunsAsync(board.Owner, board.Workspace, report)))[0] is { State: RunState.Done, OnlyDrive: true });
        Assert.Single(await app.Smtp.WaitAsync(board.Owner.Email));

        // full, then without the dashboard, then without the connection
        drive.Full = true;
        Assert.Equal((DeliveryState.Failed, "There is no space left in MatDrive."), await DriveLineAsync());
        drive.Full = false;
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().WorkspaceAccess.Where(x => x.WorkspaceId == board.Workspace && x.AccountId == editor.Id).ExecuteDeleteAsync());
        Assert.Equal((DeliveryState.Skipped, "No access to the dashboard."), await DriveLineAsync());
        await DriveAsync(async x =>
        {
            await x.LeaveAsync(editor);
            return 0;
        });
        Assert.Equal((DeliveryState.Failed, "The connection with MatDrive no longer exists. Choose the file or folder again."), await DriveLineAsync());
        Assert.Equal(5, drive.Items.Count);

        // a folder needs a file, and a report without recipients needs a folder
        await ConnectAsync(board.Owner, drive);
        await StoreInAsync(board.Owner, folder);
        var open = await ReportsAsync(x => x.OpenAsync(board.Owner, board.Workspace, report));
        ReportForm Form(bool pdf, params string[] who) => new("Woche", null, new Dictionary<string, IReadOnlyList<string>>(), pdf, false, true, false, EveryMorning, who, null, open.Version);
        Assert.Equal("Report.DriveNeedsFile", await KeyAsync(() => ReportsAsync(x => x.SaveAsync(board.Owner, board.Workspace, report, 0, Form(false, "p" + board.Owner.Id)))));
        await ReportsAsync(x => x.SaveAsync(board.Owner, board.Workspace, report, 0, Form(true)));
        Assert.Equal(DeliveryState.Sent, (await DriveLineAsync()).State);
        Assert.Equal("Report.Nobody", await KeyAsync(async () =>
        {
            await app.WithAsync(sp => sp.GetRequiredService<ReportService>().StoreInAsync(board.Owner, board.Workspace, report, null));
            return 0;
        }));

        Task StoreInAsync(Person person, long into) => app.WithAsync(async sp => await sp.GetRequiredService<ReportService>().StoreInAsync(person, board.Workspace, report, await sp.GetRequiredService<DriveService>().LookAsync(person, into)));

        async Task<(DeliveryState State, string? Reason)> DriveLineAsync()
        {
            var again = await RunReportAsync(report);
            return (await ReportsAsync(x => x.RunAsync(board.Owner, board.Workspace, report, again))).Lines.Where(x => x.Name.StartsWith("MatDrive", StringComparison.Ordinal)).Select(x => (x.State, x.Reason)).Single();
        }
    }

    [SkippableFact]
    public async Task What_is_on_the_screen_goes_into_a_folder()
    {
        TestApp.Need();
        var drive = new FakeDrive();
        var board = await SharedBoard.MakeAsync(app);
        app.Web = drive.Answer;
        var reader = await board.StrangerAsync("Nora");
        await board.GiveAsync(reader);
        await board.LimitAsync(reader, "Nord");
        var browser = await app.SignInAsync(reader.Email);
        Assert.DoesNotContain(board.At + "/drive", await browser.GetStringAsync(new Uri(board.At, UriKind.Relative)), StringComparison.Ordinal);
        Assert.Contains("/account/drive?back=", await browser.GetStringAsync(new Uri(board.At + "/drive", UriKind.Relative)), StringComparison.Ordinal);
        await ConnectAsync(reader, drive);
        var folder = drive.Folder("Ablage");
        Assert.Contains(board.At + "/drive", await browser.GetStringAsync(new Uri(board.At, UriKind.Relative)), StringComparison.Ordinal);
        var page = $"{board.At}/drive?f.f1=Nord&folder={folder}";
        Assert.Contains("Ablage", await browser.GetStringAsync(new Uri(page, UriKind.Relative)), StringComparison.Ordinal);
        foreach (var what in new[] { "page", "excel" })
        {
            var answer = await TestApp.SendAsync(browser, page, ("What", what));
            Assert.Equal((HttpStatusCode.Redirect, board.At + "?f.f1=Nord"), (answer.StatusCode, answer.Headers.Location?.OriginalString));
        }

        var files = drive.Items.Values.Where(x => x.Parent == folder).ToList();
        Assert.Equal(2, files.Count);
        var text = ExportTests.Words(files.Single(x => x.Name.EndsWith(".pdf", StringComparison.Ordinal)).Bytes!).Words + MailApp.Book(files.Single(x => x.Name.EndsWith(".xlsx", StringComparison.Ordinal)).Bytes!);
        Assert.Contains("318", text, StringComparison.Ordinal);
        Assert.True(!text.Contains("415", StringComparison.Ordinal) && !text.Contains("Süd", StringComparison.Ordinal));

        // the way back after connecting stays inside MatBi
        Assert.DoesNotContain("evil", await browser.GetStringAsync(new Uri("/account/drive?renew=true&back=https://evil.example", UriKind.Relative)), StringComparison.Ordinal);
    }

    private async Task<(Person Person, long Workspace, FakeDrive Drive)> PlaceAsync(bool connected = true)
    {
        var drive = new FakeDrive();
        app.Web = drive.Answer;
        var person = await app.PersonAsync("D" + Guid.NewGuid().ToString("N")[..8], AppRole.Creator);
        var workspace = await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().CreateAsync(person, new WorkspaceForm("Drive", null, "#6d5df6", false, 0)));
        if (connected)
        {
            await ConnectAsync(person, drive);
        }

        return (person, workspace, drive);
    }

    private async Task ConnectAsync(Person person, FakeDrive drive)
    {
        drive.Approval = "done";
        Assert.Equal(AppApproval.Connected, await DriveAsync(async x => await x.ConnectAsync(person, (await x.AskAsync(person, FakeDrive.Address, "bi.example")).Ticket)));
    }

    private Task<T> DriveAsync<T>(Func<DriveService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<DriveService>()));

    private Task<T> SourcesAsync<T>(Func<DataSourceService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<DataSourceService>()));

    private Task<T> ReportsAsync<T>(Func<ReportService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<ReportService>()));

    private static async Task<string> KeyAsync<T>(Func<Task<T>> work) => (await Assert.ThrowsAsync<RuleException>(work)).Key;

    private Task<long> ImportAsync(Person person, long workspace, long source, long import = 0) => app.WithAsync(async sp =>
    {
        var imports = sp.GetRequiredService<ImportService>();
        var version = import == 0 ? 0 : (await imports.OpenAsync(person, workspace, import)).Version;
        return await imports.SaveAsync(person, workspace, import, new ImportForm("Datei", source, "Datei", new ReadSettings(), LoadMode.All, null, null, new Plan(Schedule.Minutes, 15, null), version));
    });

    /// <summary>One run from its beginning to its end.</summary>
    private Task RunAsync(long import, bool scheduled) => app.WithAsync(async sp =>
    {
        var runner = sp.GetRequiredService<ImportRunner>();
        await runner.WorkAsync(await runner.BeginAsync(import, scheduled, CancellationToken.None), CancellationToken.None);
    });

    private async Task<long> RunReportAsync(long report)
    {
        var run = await app.WithAsync(sp => sp.GetRequiredService<ReportRunner>().BeginAsync(report, null, false, CancellationToken.None));
        await app.Factory.Services.GetRequiredService<ReportWorker>().RunAsync(run, CancellationToken.None);
        return run;
    }

    private Task<IReadOnlyList<RunView>> RunsAsync(Person person, long workspace, long import) => app.WithAsync(sp => sp.GetRequiredService<ImportService>().RunsAsync(person, workspace, import));

    private static (RunState State, string? Error) Last(IReadOnlyList<RunView> runs) => (runs[0].State, runs[0].Error);

    private async Task<IReadOnlyList<ColumnView>> ColumnsAsync(Person person, long workspace, long import)
    {
        var table = (await app.WithAsync(sp => sp.GetRequiredService<ImportService>().OpenAsync(person, workspace, import))).TableId;
        return await app.WithAsync(sp => sp.GetRequiredService<TableService>().ColumnsAsync(person, workspace, table));
    }

    private async Task<IReadOnlyList<string>> RowsAsync(Person person, long workspace, long import)
    {
        var table = (await app.WithAsync(sp => sp.GetRequiredService<ImportService>().OpenAsync(person, workspace, import))).TableId;
        var page = await app.WithAsync(sp => sp.GetRequiredService<TableService>().RowsAsync(person, workspace, table, 1));
        return [.. page.Rows.Select(x => string.Join('|', x.Select(y => y is null ? "" : Values.Text(y))))];
    }

    private static Task UntilAsync(Func<bool> done) => UntilAsync(() => Task.FromResult(done()));

    private static async Task UntilAsync(Func<Task<bool>> done)
    {
        for (var i = 0; i < 200; i++)
        {
            if (await done())
            {
                return;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException();
    }
}
