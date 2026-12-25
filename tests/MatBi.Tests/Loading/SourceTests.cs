using System.IO.Compression;
using System.Net;
using System.Text;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Loading;
using MatBi.Infrastructure.Sources;
using MatBi.Infrastructure.Workspaces;
using MatBi.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Loading;

/// <summary>Each kind of source, what it refuses, and who may use it. SQL Server and MySQL are not tried here: the tests have no such server.</summary>
public sealed class SourceTests(TestApp app) : IClassFixture<TestApp>
{
    [SkippableFact]
    public async Task An_excel_file_gives_typed_columns()
    {
        TestApp.Need();
        var (person, workspace) = await PlaceAsync();
        var id = await DoAsync(x => x.SaveAsync(person, workspace, 0, Upload("Verkauf.xlsx", Workbook())));
        Assert.Equal(["Leer", "Verkauf"], await DoAsync(x => x.PartsAsync(person, workspace, id)));
        var preview = await DoAsync(x => x.PreviewAsync(person, workspace, id, new ReadSettings { Sheet = "Verkauf" }));
        Assert.Equal([("Ort", ColumnType.Text), ("Betrag", ColumnType.Decimal), ("Anzahl", ColumnType.Whole), ("Bar", ColumnType.YesNo)], preview.Columns);
        Assert.Equal(["Köln", 12.5m, 3L, true], preview.Rows[0]);
        Assert.Equal("Load.Empty", (await FailsAsync(x => x.PreviewAsync(person, workspace, id, new ReadSettings { Sheet = "Leer" }))).Key);

        Assert.Equal("Rule.FileKind", (await FailsAsync(x => x.SaveAsync(person, workspace, 0, Upload("a.exe", [1, 2])))).Key);
        Assert.Equal("Load.NoWorkbook", (await FailsAsync(x => x.SaveAsync(person, workspace, 0, Upload("a.xlsx", [0x50, 0x4B, 3, 4, 9, 9])))).Key);
        Assert.Equal("Rule.File", (await FailsAsync(x => x.SaveAsync(person, workspace, 0, Upload("a.csv", null)))).Key);
    }

    [SkippableFact]
    public async Task A_postgres_source_is_only_read()
    {
        TestApp.Need();
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Database.ExecuteSqlRawAsync(
            "create table shop (id int, price numeric(10,2), day date, at timestamptz, ok boolean, name text); insert into shop values (1, 1.5, '2026-12-31', '2026-07-01 12:00+00', true, '007'), (2, 2.5, null, null, false, 'x')"));
        var (person, workspace) = await PlaceAsync();
        var login = TestApp.ServerLogin;
        var form = new SourceForm("Shop", SourceKind.Postgres, new SourceSettings { Host = login.Host, Port = login.Port, Database = app.DatabaseName, User = login.Username }, login.Password, 0);
        await DoAsync(x => Nothing(x.TestAsync(person, workspace, 0, form)));
        var wrong = await FailsAsync(x => Nothing(x.TestAsync(person, workspace, 0, form with { Secret = "wrong-secret" })));
        Assert.Equal("Load.Database", wrong.Key);
        Assert.DoesNotContain("wrong-secret", string.Join(' ', wrong.Values), StringComparison.Ordinal);

        var carried = await DoAsync(x => Task.FromResult(x.Seal(form)));
        Assert.DoesNotContain(login.Password!, carried, StringComparison.Ordinal);
        var id = await DoAsync(x => x.SaveAsync(person, workspace, 0, form with { Secret = null, SealedSecret = carried })); // as after a test in the page
        Assert.Contains("public.shop", (await DoAsync(x => x.PartsAsync(person, workspace, id)))!);
        var preview = await DoAsync(x => x.PreviewAsync(person, workspace, id, new ReadSettings { Table = "public.shop" }));
        Assert.Equal([ColumnType.Whole, ColumnType.Decimal, ColumnType.Date, ColumnType.DateTime, ColumnType.YesNo, ColumnType.Text], preview.Columns.Select(x => x.Type));
        Assert.Equal([1L, 1.5m, new DateOnly(2026, 12, 31), new DateTime(2026, 7, 1, 12, 0, 0), true, "007"], preview.Rows[0]);

        foreach (var query in (string[])["delete from shop returning id", "commit; delete from shop", "select 1; drop table shop"])
        {
            Assert.StartsWith("Load.", (await FailsAsync(x => x.PreviewAsync(person, workspace, id, new ReadSettings { Query = query }))).Key, StringComparison.Ordinal);
        }

        Assert.Equal(2, (await DoAsync(x => x.PreviewAsync(person, workspace, id, new ReadSettings { Query = "select name from shop order by id;" }))).Rows.Count);

        var stored = await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().DataSources.AsNoTracking().SingleAsync(x => x.Id == id));
        Assert.DoesNotContain(login.Password!, stored.ProtectedSecret, StringComparison.Ordinal);
        var moved = form with { Secret = null, Settings = form.Settings with { Host = "other.example" }, Version = stored.Version };
        Assert.Equal("Rule.SecretAgain", (await FailsAsync(x => x.SaveAsync(person, workspace, id, moved))).Key);
        Assert.Equal("Rule.SecretAgain", (await FailsAsync(x => Nothing(x.TestAsync(person, workspace, id, moved)))).Key);
        await DoAsync(x => x.SaveAsync(person, workspace, id, form with { Name = "Renamed", Secret = null, Version = stored.Version }));
    }

    [SkippableFact]
    public async Task Only_rows_of_the_last_days_leave_a_database()
    {
        TestApp.Need();
        await app.WithAsync(sp => sp.GetRequiredService<MatBiDbContext>().Database.ExecuteSqlRawAsync("create table log as select x as id, timestamp '2026-01-01' + x * interval '1 day' as at from generate_series(1, 100) x"));
        var login = TestApp.ServerLogin;
        await using var rows = new DatabaseRows(SourceKind.Postgres, new SourceSettings { Host = login.Host, Port = login.Port, Database = app.DatabaseName, User = login.Username }, login.Password, new ReadSettings { Table = "public.log" });
        Assert.Equal(100, await CountAsync(rows));
        rows.Above = ("id", 98L);
        Assert.Equal(2, await CountAsync(rows));
        rows.Above = ("at", new DateTime(2026, 1, 1).AddDays(98));
        Assert.Equal(3, await CountAsync(rows)); // a day more than new, the loader leaves it out
    }

    [SkippableFact]
    public async Task Json_from_a_web_address()
    {
        TestApp.Need();
        var (person, workspace) = await PlaceAsync();
        var keys = new List<string?>();
        app.Web = request =>
        {
            keys.Add(request.Headers.TryGetValues("X-Key", out var values) ? values.Single() : null);
            return request.RequestUri!.Host switch
            {
                "data.example" => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("http://other.example/x") } },
                "other.example" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"count":2,"meta":{"items":3},"data":{"items":[{"id":1,"when":"2026-12-31","to":{"city":"Köln"},"tags":["a"]},{"id":2.5,"extra":true}]}}""") },
                "evil.example" => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("http://127.0.0.1:9/") } },
                "broken.example" => new HttpResponseMessage(HttpStatusCode.NotFound),
                _ => null,
            };
        };

        Task<long> SaveAsync(string url) => DoAsync(x => x.SaveAsync(person, workspace, 0, new SourceForm("Web", SourceKind.Web, new SourceSettings { Url = url, Header = "X-Key" }, "s3cret", 0)));
        var id = await SaveAsync("http://data.example/list");
        var preview = await DoAsync(x => x.PreviewAsync(person, workspace, id, new ReadSettings { Path = "data.items" }));
        Assert.Equal([("id", ColumnType.Decimal), ("when", ColumnType.Date), ("to.city", ColumnType.Text), ("tags", ColumnType.Text), ("extra", ColumnType.YesNo)], preview.Columns);
        Assert.Equal([1m, new DateOnly(2026, 12, 31), "Köln", "[\"a\"]", null], preview.Rows[0]);
        Assert.Equal(["s3cret", null], keys); // the secret does not follow a redirect to another server
        Assert.Equal("Load.NoList", (await FailsAsync(x => x.PreviewAsync(person, workspace, id, new ReadSettings { Path = "meta.items" }))).Key);

        foreach (var url in (string[])["http://evil.example/", "http://127.0.0.1/", "http://localhost:5432/", "http://[::1]/", "http://169.254.169.254/latest", "http://[::ffff:127.0.0.1]/", "http://0.0.0.0/"])
        {
            var bad = await SaveAsync(url);
            Assert.Equal("Load.Address", (await FailsAsync(x => x.PreviewAsync(person, workspace, bad, new ReadSettings()))).Key);
        }

        var broken = await SaveAsync("http://broken.example/");
        Assert.Equal("Load.Http", (await FailsAsync(x => x.PreviewAsync(person, workspace, broken, new ReadSettings()))).Key);
        Assert.Equal("Rule.Url", (await FailsAsync(x => x.SaveAsync(person, workspace, 0, new SourceForm("Web", SourceKind.Web, new SourceSettings { Url = "file:///etc/passwd" }, null, 0)))).Key);
    }

    [SkippableFact]
    public async Task Sources_belong_to_those_who_may_change_the_workspace()
    {
        TestApp.Need();
        var (owner, workspace) = await PlaceAsync();
        var (viewer, stranger) = (await app.PersonAsync("Viewer9"), await app.PersonAsync("Stranger9"));
        await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().ShareAsync(owner, workspace, "p" + viewer.Id, WorkspaceLevel.View));
        var id = await DoAsync(x => x.SaveAsync(owner, workspace, 0, Upload("a.csv", "A;B\n1;2\n"u8.ToArray())));
        var (other, otherWorkspace) = await PlaceAsync();

        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => x.ListAsync(viewer, workspace)));
        await Assert.ThrowsAsync<ForbiddenException>(() => DoAsync(x => x.PreviewAsync(viewer, workspace, id, new ReadSettings())));
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => x.OpenAsync(stranger, workspace, id)));
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => x.OpenAsync(other, otherWorkspace, id)));
        await Assert.ThrowsAsync<NotFoundException>(() => DoAsync(x => Nothing(x.DeleteAsync(other, otherWorkspace, id))));
        await DoAsync(x => Nothing(x.DeleteAsync(owner, workspace, id)));
        Assert.Empty(await DoAsync(x => x.ListAsync(owner, workspace)));
    }

    private static async Task<int> CountAsync(RowSource rows)
    {
        await using var reader = await rows.OpenAsync(CancellationToken.None);
        var count = 0;
        while (await reader.NextAsync(CancellationToken.None))
        {
            count++;
        }

        return count;
    }

    private static SourceForm Upload(string name, byte[]? content) => new(name, SourceKind.File, new SourceSettings(), null, 0, name, content is null ? null : new MemoryStream(content));

    private static async Task<int> Nothing(Task work)
    {
        await work;
        return 0;
    }

    private Task<T> DoAsync<T>(Func<DataSourceService, Task<T>> work) => app.WithAsync(sp => work(sp.GetRequiredService<DataSourceService>()));

    private Task<RuleException> FailsAsync<T>(Func<DataSourceService, Task<T>> work) => Assert.ThrowsAsync<RuleException>(() => DoAsync(work));

    private async Task<(Person Person, long Workspace)> PlaceAsync()
    {
        var person = await app.PersonAsync("S" + Guid.NewGuid().ToString("N")[..8], AppRole.Creator);
        return (person, await app.WithAsync(sp => sp.GetRequiredService<WorkspaceService>().CreateAsync(person, new WorkspaceForm("Data", null, "#6d5df6", false, 0))));
    }

    /// <summary>The smallest workbook Excel would open: an empty sheet and one with four columns.</summary>
    private static byte[] Workbook()
    {
        const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        static string Text(string cell, string text) => $"<c r=\"{cell}\" t=\"inlineStr\"><is><t>{text}</t></is></c>";
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
        {
            void Add(string name, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(xml);
            }

            Add("[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/><Override PartName=\"/xl/worksheets/sheet2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>");
            Add("_rels/.rels", $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"r1\" Type=\"{Rel}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Add("xl/workbook.xml", $"<workbook xmlns=\"{Main}\" xmlns:r=\"{Rel}\"><sheets><sheet name=\"Leer\" sheetId=\"1\" r:id=\"r1\"/><sheet name=\"Verkauf\" sheetId=\"2\" r:id=\"r2\"/></sheets></workbook>");
            Add("xl/_rels/workbook.xml.rels", $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"r1\" Type=\"{Rel}/worksheet\" Target=\"worksheets/sheet1.xml\"/><Relationship Id=\"r2\" Type=\"{Rel}/worksheet\" Target=\"worksheets/sheet2.xml\"/></Relationships>");
            Add("xl/worksheets/sheet1.xml", $"<worksheet xmlns=\"{Main}\"><sheetData/></worksheet>");
            Add("xl/worksheets/sheet2.xml", $"<worksheet xmlns=\"{Main}\"><sheetData><row r=\"1\">{Text("A1", "Ort")}{Text("B1", "Betrag")}{Text("C1", "Anzahl")}{Text("D1", "Bar")}</row>"
                + $"<row r=\"2\">{Text("A2", "Köln")}<c r=\"B2\"><v>12.5</v></c><c r=\"C2\"><v>3</v></c><c r=\"D2\" t=\"b\"><v>1</v></c></row>"
                + $"<row r=\"4\">{Text("A4", "Bonn")}<c r=\"B4\"><v>2</v></c><c r=\"C4\"><v>4</v></c><c r=\"D4\" t=\"b\"><v>0</v></c></row></sheetData></worksheet>");
        }

        return file.ToArray();
    }
}
