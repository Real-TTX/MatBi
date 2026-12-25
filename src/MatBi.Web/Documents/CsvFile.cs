using System.Globalization;
using System.Text;
using MatBi.Core.Data;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Documents;

/// <summary>A tile as CSV the way the table program of the reader opens it: semicolon and comma in German, comma and point in English. UTF-8 with its mark, so that umlauts stay umlauts.</summary>
public static class CsvFile
{
    public const string Type = "text/csv; charset=utf-8";

    /// <summary>What a table program would take for the start of a formula.</summary>
    internal static bool LooksLikeFormula(string text) => text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n' or '＝' or '＋' or '－' or '＠';

    public static byte[] Write(TileSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var german = PageTexts.Language == Languages.German;
        var (between, numbers) = (german ? ';' : ',', CultureInfo.GetCultureInfo(german ? "de-DE" : "en-GB"));
        var text = new StringBuilder();
        Line(sheet.Columns.Select(x => (object?)x.Name));
        foreach (var row in sheet.Rows)
        {
            Line(row);
        }

        if (sheet.Cut)
        {
            Line([PageTexts.Get("File.Cut", sheet.Rows.Count.ToString("N0", numbers))]);
        }

        return [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text.ToString())];

        void Line(IEnumerable<object?> cells) => text.AppendJoin(between, cells.Select(Cell)).Append("\r\n");

        string Cell(object? value)
        {
            // a number is no text and stands as it is, also a negative one
            var written = value switch { decimal exact => exact.ToString("0.############", numbers), string own => LooksLikeFormula(own) ? "'" + own : own, _ => Cells.Text(value) };
            return written.AsSpan().ContainsAny([between, '"', '\r', '\n']) ? "\"" + written.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : written;
        }
    }
}
