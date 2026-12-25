using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using ExcelDataReader;
using MatBi.Core;
using MatBi.Core.Dashboards;
using MatBi.Core.Enums;
using MatBi.Core.Model;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Dashboards;
using MatBi.Tests.Support;
using MatBi.Web.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;

namespace MatBi.Tests.Sharing;

/// <summary>What somebody takes away: the numbers they may see, in files other programs read, and nothing in them that runs.</summary>
public sealed class ExportTests(TestApp app) : IClassFixture<TestApp>
{
    [SkippableFact]
    public async Task Every_file_has_the_rights_of_whoever_takes_it()
    {
        TestApp.Need();
        var board = await SharedBoard.MakeAsync(app);
        var reader = await board.StrangerAsync("Nora");
        await board.GiveAsync(reader);
        await board.LimitAsync(reader, "Nord");
        await app.WithAsync(sp => sp.GetRequiredService<Infrastructure.Data.MatBiDbContext>().Accounts.Where(x => x.Id == reader.Id || x.Id == board.Owner.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.Language, "de")));
        using var owner = await app.SignInAsync(board.Owner.Email);
        using var nora = await app.SignInAsync(reader.Email);

        Assert.Equal("Name;Umsatz\r\nNord;318\r\nSüd;97\r\n", await CsvAsync(owner, board, "t2"));
        Assert.Equal("Name;Umsatz\r\nNord;318\r\n", await CsvAsync(nora, board, "t2"));
        Assert.Equal("Name;Umsatz\r\n", (await CsvAsync(nora, board, "t2", "&f.f1=S%C3%BCd"))[..13]);
        Assert.Equal("Umsatz\r\n318\r\n", await CsvAsync(nora, board, "t1"));

        var all = await ExcelAsync(owner, board, "t3");
        Assert.Contains(all, x => x[0] is "Gesamt" && (double)x[1]! == 415);
        var nord = await ExcelAsync(nora, board, "t3");
        Assert.Equal(["Kunde", "Anna", "Cara", "Gesamt"], nord.Select(x => (string)x[0]!).Order().OrderBy(x => x == "Kunde" ? 0 : 1));
        Assert.Equal(318, nord.Where(x => x[1] is double && x[0] is not "Gesamt").Sum(x => (double)x[1]!));

        var (words, pages) = await PdfAsync(owner, board, "&pages=all");
        Assert.True(words.Contains("415", StringComparison.Ordinal) && words.Contains("Süd", StringComparison.Ordinal), words);
        Assert.Contains($"Seite 1 von {pages}", words, StringComparison.Ordinal);
        (words, _) = await PdfAsync(nora, board, "&pages=all&f.f1=Nord&f.f2=ThisYear");
        Assert.Contains("Region: Nord", words.Replace("Name: Nord", "Region: Nord", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains($"Dieses Jahr (01.01.{DateTime.Today.Year}", words, StringComparison.Ordinal);
        (words, _) = await PdfAsync(nora, board, "");
        Assert.True(words.Contains("318", StringComparison.Ordinal) && !words.Contains("415", StringComparison.Ordinal) && !words.Contains("Süd", StringComparison.Ordinal), words);
        Assert.Contains("Ohne Filter", words, StringComparison.Ordinal);

        // the whole dashboard in one file: the figures on one sheet, the other tiles on their own
        var book = await BookAsync(owner, board);
        Assert.Contains("415", book, StringComparison.Ordinal);
        Assert.Contains("Süd", book, StringComparison.Ordinal);
        Assert.Contains("name=\"Kennzahlen\"", book, StringComparison.Ordinal);
        book = await BookAsync(nora, board);
        Assert.Contains("318", book, StringComparison.Ordinal);
        Assert.True(!book.Contains("415", StringComparison.Ordinal) && !book.Contains("Süd", StringComparison.Ordinal), book);

        // nobody gets a file of what they may not see, and a link has none at all
        using var stranger = await app.SignInAsync((await board.StrangerAsync("Udo")).Email);
        foreach (var address in (string[])["?handler=Csv&tile=t2", "?handler=Excel&tile=t2", "?handler=Pdf", "?handler=Book"])
        {
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(new Uri($"{board.At}/data{address}", UriKind.Relative))).StatusCode);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync(new Uri($"{board.At}/data?handler=Csv&tile=t2&f.f9=x", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(new Uri($"{board.At}/data?handler=Csv&tile=t99", UriKind.Relative))).StatusCode);
        Assert.Null(typeof(Web.Pages.Links.DataModel).GetMethod("OnGetCsvAsync"));
        Assert.Null(typeof(Web.Pages.Links.DataModel).GetMethod("OnGetPdfAsync"));
        Assert.Null(typeof(Web.Pages.Links.DataModel).GetMethod("OnGetBookAsync"));
    }

    private static async Task<string> BookAsync(HttpClient browser, SharedBoard board)
    {
        var file = await browser.GetByteArrayAsync(new Uri($"{board.At}/data?handler=Book&version=1&p=p1", UriKind.Relative));
        Valid(file);
        return MailApp.Book(file);
    }

    [Fact]
    public void Nothing_in_a_file_is_taken_for_a_formula()
    {
        using var german = new Speaking("de");
        string[] nasty = ["=1+1", "+49 221 1", "-cmd|' /C calc'!A0", "@SUM(A1)", "\t=1", "=HYPERLINK(\"http://example.com\";\"x\")", "a;b\"c", "Grüße\nzwei Zeilen", "ganz normal", "\u0001x"];
        var sheet = new TileSheet([new SheetColumn("=Kopf"), new SheetColumn("Wert", new ResultMeasure(1, "Wert", NumberFormat.Currency, 2, "€"))], [.. nasty.Select((x, i) => (IReadOnlyList<object?>)[x, -1.5m * i])], null, false);

        var csv = Encoding.UTF8.GetString(CsvFile.Write(sheet).AsSpan(3));
        var firsts = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Select(x => x.TrimStart('"')).ToList();
        Assert.StartsWith("'=Kopf", firsts[0], StringComparison.Ordinal);
        Assert.All(firsts.Take(7), x => Assert.StartsWith("'", x, StringComparison.Ordinal));
        Assert.Contains("\"a;b\"\"c\";-9", csv, StringComparison.Ordinal); // a negative number stays a number
        Assert.Contains(";-1,5\r\n", csv, StringComparison.Ordinal);

        var file = ExcelFile.Write([("Tests: [a]/b?", sheet), ("tests a b", sheet), ("Info", sheet)], [("Dashboard", "=1+1")]);
        Valid(file);
        using var zip = new ZipArchive(new MemoryStream(file));
        using var text = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var xml = text.ReadToEnd();
        Assert.DoesNotContain("<f", xml, StringComparison.Ordinal); // no cell with a formula
        Assert.Contains("<c r=\"A2\" s=\"4\" t=\"inlineStr\">", xml, StringComparison.Ordinal); // and it stays a text when somebody edits it
        var lines = Read(file);
        Assert.Equal(["=Kopf", .. nasty.SkipLast(1), "x"], lines.Select(x => (string)x[0]!));
        Assert.Equal(-1.5, lines[2][1]);
    }

    [Fact]
    public void Numbers_and_dates_are_real_ones()
    {
        using var german = new Speaking("de");
        var sheet = new TileSheet(
            [new SheetColumn("Monat", null, TimeGranularity.Month), new SheetColumn("Tag"), new SheetColumn("Zeit"), new SheetColumn("Anteil", new ResultMeasure(1, "", NumberFormat.Percent, 1, null)), new SheetColumn("Umsatz", new ResultMeasure(1, "", NumberFormat.Currency, 2, "CHF")), new SheetColumn("Nummer"), new SheetColumn("Ja")],
            [[new DateOnly(2026, 3, 1), new DateOnly(2026, 12, 24), new DateTime(2026, 12, 24, 18, 30, 0), 0.183m, 1234567.891m, 1234567890123456789L, true], [null, new DateOnly(1650, 1, 1), null, null, -2m, 12L, false]], ["Gesamt", null, null, 0.2m, 5m, null, null], true);
        var file = ExcelFile.Write([("Überblick", sheet)], []);
        Valid(file);
        var lines = Read(file);
        Assert.Equal([new DateTime(2026, 3, 1), new DateTime(2026, 12, 24), new DateTime(2026, 12, 24, 18, 30, 0), 0.183, 1234567.891, "1234567890123456789", true], lines[1]);
        Assert.Equal([null, "01.01.1650", null, null, -2.0, 12.0, false], lines[2]);
        Assert.Equal(["Gesamt", null, null, 0.2, 5.0, null, null], lines[3]);
        Assert.Equal("Nur die ersten 2 Zeilen, es gibt mehr.", lines[4][0]);

        Assert.Equal("Monat;Tag;Zeit;Anteil;Umsatz;Nummer;Ja\r\n01.03.2026;24.12.2026;24.12.2026 18:30;0,183;1234567,891;1234567890123456789;Ja\r\n;01.01.1650;;;-2;12;Nein\r\nNur die ersten 2 Zeilen, es gibt mehr.\r\n", Encoding.UTF8.GetString(CsvFile.Write(sheet).AsSpan(3)));
        using var english = new Speaking("en");
        Assert.StartsWith("Monat,Tag,Zeit,Anteil,Umsatz,Nummer,Ja\r\n2026-03-01,2026-12-24,2026-12-24 18:30,0.183,1234567.891,", Encoding.UTF8.GetString(CsvFile.Write(sheet).AsSpan(3)), StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task A_long_table_goes_over_several_pages_with_its_head_and_a_limit_is_said()
    {
        TestApp.Need();
        using var german = new Speaking("de");
        var board = await SharedBoard.MakeAsync(app);
        var names = new BoardNames(new Dictionary<long, BoardColumn>(), new Dictionary<long, ResultMeasure>());
        var tile = new DashboardTile { Id = "t1", Kind = TileKind.Table, Title = "Alle Straßen", Measures = [1], Rows = [new QueryDimension(1)], W = 6, H = 6 };
        var second = tile with { Id = "t2", Kind = TileKind.Number, X = 6 };
        var measure = new ResultMeasure(1, "Umsätze", NumberFormat.Currency, 2, null);
        var result = new QueryResult([new ResultDimension(1, "Straße", "T", Core.Data.ColumnType.Text, TimeGranularity.None)], [measure], [.. Enumerable.Range(1, 200).Select(i => new ResultRow([$"Gäßchen {i:000}"], [i * 1.5m], []))], new ResultRow([null], [30150m], []), true, null, null);
        var page = new DashboardPage { Id = "p1", Name = "Übersicht", Tiles = [tile, second] };
        var document = new DashboardDocument { Pages = [page] };
        var printed = new PrintedBoard("Größen & Mengen", document, names, [new PrintedPage(page, 0, new BoardState(), [new PrintedTile(tile, new TileData(tile, result) { Page = 1 }, null, null), new PrintedTile(second, null, new RuleException("Query.TooSlow"), null)])], DateTime.UtcNow, new DateOnly(2026, 12, 24));
        var (words, pages) = Words(BoardPdf.Write(printed, "Ein Satz über die Zahlen.", "Nora Nord"));
        if (Environment.GetEnvironmentVariable("MATBI_PICTURES") is { Length: > 0 } folder)
        {
            await File.WriteAllBytesAsync(Path.Combine(folder, "long-table.pdf"), BoardPdf.Write(printed, "Ein Satz über die Zahlen.", "Nora Nord"));
        }

        Assert.Equal(4, pages); // the tiles, and the table in three columns beside each other
        Assert.True(words.Contains("Gäßchen 001", StringComparison.Ordinal) && words.Contains("Gäßchen 200", StringComparison.Ordinal) && words.Contains("Gäßchen 137", StringComparison.Ordinal), words[..400]);
        Assert.Equal(1 + 7 + 1, words.Split("Umsätze").Length); // the head stands above every column
        Assert.Contains("Vollständig auf Seite 2", words, StringComparison.Ordinal);
        Assert.Contains("Nur die ersten 200 Zeilen, es gibt mehr.", words, StringComparison.Ordinal);
        Assert.Contains("30.150,00 €", words, StringComparison.Ordinal);
        Assert.Contains("Für Nora Nord", words, StringComparison.Ordinal);
        Assert.Contains("Ein Satz über die Zahlen.", words, StringComparison.Ordinal);
        Assert.Contains($"Seite {pages} von {pages}", words, StringComparison.Ordinal);
        _ = board;
    }

    [Fact]
    public void Every_kind_of_tile_can_be_printed()
    {
        using var german = new Speaking("de");
        var measure = new ResultMeasure(1, "Umsatz", NumberFormat.Currency, 0, null);
        var share = new ResultMeasure(2, "Quote", NumberFormat.Percent, 1, null);
        ResultDimension Kind(string name, TimeGranularity grain = TimeGranularity.None) => new(1, name, "T", grain == TimeGranularity.None ? Core.Data.ColumnType.Text : Core.Data.ColumnType.Date, grain);
        QueryDimension[] text = [new(1)], month = [new(2, TimeGranularity.Month)];
        ResultRow Row(object?[] keys, decimal?[] values, decimal?[]? before = null) => new(keys, [.. values.Cast<object?>()], [.. (before ?? []).Cast<object?>()]);
        var months = Enumerable.Range(1, 12).Select(i => new DateOnly(2026, i, 1)).ToList();
        string[] teams = ["Nord", "Süd", "West", "Übersee", "Ost", "Mitte"];
        var tiles = new List<PrintedTile>();
        void Add(DashboardTile tile, QueryResult result, Func<TileData, TileData>? more = null)
        {
            var one = tile with { Id = "t" + tiles.Count, Measures = [1] };
            tiles.Add(new PrintedTile(one, (more ?? (x => x))(new TileData(one, result)), null, null));
        }

        QueryResult Result(ResultDimension[] by, IEnumerable<ResultRow> rows, params ResultMeasure[] measures) => new(by, measures.Length == 0 ? [measure] : measures, [.. rows], null, false, null, null);
        var trend = Result([Kind("Monat", TimeGranularity.Month)], months.Select((x, i) => Row([x], [100 + i * i])));
        Add(new DashboardTile { Kind = TileKind.Number, Title = "Mehr", W = 3, H = 4, Compare = Compare.PreviousYear, Wanted = Wanted.More }, Result([], [Row([], [1234567.8m], [1000000m])]), x => x with { Compare = Compare.PreviousYear, Trend = trend });
        Add(new DashboardTile { Kind = TileKind.Number, Title = "Weniger", X = 3, W = 3, H = 4, Compare = Compare.PreviousYear, Wanted = Wanted.More }, Result([], [Row([], [0.4m], [0.5m])], share), x => x with { Compare = Compare.PreviousYear });
        Add(new DashboardTile { Kind = TileKind.Gauge, Title = "Ziel", X = 6, W = 3, H = 4 }, Result([], [Row([], [120m])]), x => x with { Target = 100 });
        var note = new DashboardTile { Id = "text", Kind = TileKind.Text, X = 9, W = 3, H = 4, Text = "# Überschrift\nEin **wichtiger** Satz mit *Betonung* und [Link](https://www.example.com).\n- erstens\n- zweitens, etwas länger als die Zeile" };
        tiles.Add(new PrintedTile(note, new TileData(note, null), null, null));
        Add(new DashboardTile { Kind = TileKind.Bar, Title = "Gestapelt", Y = 4, W = 6, H = 7, Stacked = true, Rows = month, Split = text }, Result([Kind("Monat", TimeGranularity.Month), Kind("Team")], months.SelectMany((x, i) => teams.Select((y, j) => Row([x, y], [100 + 10 * i * (j % 3)])))));
        Add(new DashboardTile { Kind = TileKind.Line, Title = "Mit Vorjahr und Lücke", X = 6, Y = 4, W = 6, H = 7, Area = true, Rows = month }, Result([Kind("Monat", TimeGranularity.Month)], months.Select((x, i) => Row([x], [i == 6 ? null : 1_000_000 + i * 90_000], [800_000 + i * 70_000]))), x => x with { Compare = Compare.PreviousYear });
        Add(new DashboardTile { Kind = TileKind.Ring, Title = "Anteile", Y = 11, W = 4, H = 6, Labels = true, Rows = text }, new QueryResult([Kind("Team")], [measure], [.. teams.Select((x, i) => Row([x], [600 - i * 90]))], Row([null], [2250]), false, null, null));
        Add(new DashboardTile { Kind = TileKind.Bar, Title = "Gewinn und Verlust", X = 4, Y = 11, W = 4, H = 6, Labels = true, Rows = text }, Result([Kind("Kunde")], Enumerable.Range(1, 14).Select(i => Row([$"Kundengruppe {i}"], [i % 3 == 0 ? -40 * i : 55 * i]))));
        Add(new DashboardTile { Kind = TileKind.Bar, Title = "Viele Bälle", X = 8, Y = 11, W = 4, H = 6, Lying = true, Rows = text }, Result([Kind("Kunde")], Enumerable.Range(1, 48).Select(i => Row([$"Straße {i}"], [5000 - 100 * i]))));
        Add(new DashboardTile { Kind = TileKind.Scatter, Title = "Punkte", Y = 17, W = 6, H = 7, Labels = true, Rows = text }, Result([Kind("Kunde")], Enumerable.Range(1, 16).Select(i => Row([$"K{i}"], [i * 1000, (i * 7 % 11) / 11m, i])), measure, share, measure with { Name = "Größe" }));
        Add(new DashboardTile { Kind = TileKind.Combo, Title = "Zwei Achsen", X = 6, Y = 17, W = 6, H = 7, Rows = month, Lines = [2] }, Result([Kind("Monat", TimeGranularity.Month)], months.Select((x, i) => Row([x], [40_000 + i * 900, 0.1m + i * 0.01m])), measure, share));
        var page = new DashboardPage { Id = "p1", Tiles = [.. tiles.Select(x => x.Tile)] };
        var names = new BoardNames(new Dictionary<long, BoardColumn>(), new Dictionary<long, ResultMeasure>());
        var file = BoardPdf.Write(new PrintedBoard("Alle Arten", new DashboardDocument { Pages = [page] }, names, [new PrintedPage(page, 0, new BoardState(), tiles)], DateTime.UtcNow, new DateOnly(2026, 12, 24)));
        if (Environment.GetEnvironmentVariable("MATBI_PICTURES") is { Length: > 0 } folder)
        {
            File.WriteAllBytes(Path.Combine(folder, "kinds.pdf"), file);
        }

        var (words, _) = Words(file);
        foreach (var word in (string[])["1.234.568 €", "23,5 %", "10 Punkte", "120 % vom Ziel", "Überschrift", "Übersee", "Umsatz (Vorjahr)", "1,2 Mio.", "-480 €", "Straße 48", "K16", "Dez 2026", "Vollständig auf Seite"])
        {
            Assert.True(words.Contains(word, StringComparison.Ordinal), word);
        }

        // one high band under a long summary: it gets lower, no page holds nothing but words
        var high = new DashboardPage { Id = "p1", Tiles = [tiles[4].Tile with { Y = 0, H = 14, W = 12 }] };
        file = BoardPdf.Write(new PrintedBoard("Hoch", new DashboardDocument { Pages = [high] }, names, [new PrintedPage(high, 0, new BoardState(), [tiles[4] with { Tile = high.Tiles[0] }])], DateTime.UtcNow, new DateOnly(2026, 12, 24)),
            string.Concat(Enumerable.Repeat("Der Umsatz liegt über dem Vorjahr und die Region Nord trägt den größten Teil davon. ", 12)));
        var (all, pages) = Words(file);
        Assert.Equal(1, pages);
        Assert.Contains("Von der KI formuliert", all, StringComparison.Ordinal);
        Assert.Contains("Gestapelt", all, StringComparison.Ordinal);
    }

    private static void Valid(byte[] file)
    {
        using var document = SpreadsheetDocument.Open(new MemoryStream(file), false);
        var wrong = new OpenXmlValidator(DocumentFormat.OpenXml.FileFormatVersions.Office2019).Validate(document).Select(x => $"{x.Part?.Uri} {x.Path?.XPath}: {x.Description}").ToList();
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    private static List<object?[]> Read(byte[] file)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var reader = ExcelReaderFactory.CreateReader(new MemoryStream(file));
        var lines = new List<object?[]>();
        while (reader.Read())
        {
            lines.Add([.. Enumerable.Range(0, reader.FieldCount).Select(reader.GetValue)]);
        }

        return lines;
    }

    private static async Task<string> CsvAsync(HttpClient browser, SharedBoard board, string tile, string more = "")
    {
        var answer = await browser.GetAsync(new Uri($"{board.At}/data?handler=Csv&version=1&tile={tile}{more}", UriKind.Relative));
        Assert.Equal("text/csv", answer.Content.Headers.ContentType!.MediaType);
        Assert.EndsWith(".csv", answer.Content.Headers.ContentDisposition!.FileNameStar, StringComparison.Ordinal);
        var bytes = await answer.Content.ReadAsByteArrayAsync();
        Assert.Equal(Encoding.UTF8.Preamble.ToArray(), bytes[..3]);
        return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
    }

    private static async Task<List<object?[]>> ExcelAsync(HttpClient browser, SharedBoard board, string tile)
    {
        var file = await browser.GetByteArrayAsync(new Uri($"{board.At}/data?handler=Excel&version=1&tile={tile}", UriKind.Relative));
        Valid(file);
        return Read(file);
    }

    private static async Task<(string Words, int Pages)> PdfAsync(HttpClient browser, SharedBoard board, string more)
    {
        var answer = await browser.GetAsync(new Uri($"{board.At}/data?handler=Pdf&version=1{more}", UriKind.Relative));
        Assert.True(answer.Content.Headers.ContentType!.MediaType == "application/pdf", $"{answer.StatusCode} {await answer.Content.ReadAsStringAsync()}");
        return Words(await answer.Content.ReadAsByteArrayAsync());
    }

    internal static (string Words, int Pages) Words(byte[] file)
    {
        using var pdf = PdfDocument.Open(file);
        return (string.Join("\n", pdf.GetPages().Select(x => x.Text)), pdf.NumberOfPages);
    }
}
