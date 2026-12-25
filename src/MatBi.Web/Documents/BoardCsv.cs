using System.IO.Compression;
using MatBi.Core;
using MatBi.Infrastructure.Dashboards;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Documents;

/// <summary>A whole dashboard, or a page of it, as CSV. A CSV holds one table, so there is one file for each tile, and more than one of them go into a ZIP.</summary>
public static class BoardCsv
{
    public static (string Ending, byte[] Bytes) Write(PrintedBoard board)
    {
        var (tables, _, problems) = BoardBook.Sheets(board);
        var sheets = tables.ToList();
        if (problems.Count > 0 || sheets.Count == 0)
        {
            sheets.Add((T("File.Note"), new TileSheet([new(T("Page.Name")), new(T("File.Note"))], [.. problems.Select(x => (IReadOnlyList<object?>)[x.Name, x.Why])], null, false)));
        }

        if (sheets is [var (_, only)])
        {
            return ("csv", CsvFile.Write(only));
        }

        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, true))
        {
            var width = sheets.Count.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
            foreach (var ((name, sheet), i) in sheets.Select((x, i) => (x, i + 1)))
            {
                var entry = archive.CreateEntry(FileNames.Of("csv", board.Today, i.ToString("D" + width, System.Globalization.CultureInfo.InvariantCulture), name));
                using var stream = entry.Open();
                stream.Write(CsvFile.Write(sheet));
            }
        }

        return ("zip", memory.ToArray());
    }

    private static string T(string key) => PageTexts.Get(key);
}
