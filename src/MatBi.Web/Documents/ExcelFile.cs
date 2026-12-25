using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using MatBi.Core.Data;
using MatBi.Core.Enums;
using MatBi.Web.Infrastructure;

namespace MatBi.Web.Documents;

/// <summary>
/// A tile as an Excel file with real numbers and dates. The file is small enough to be written by hand (ECMA-376, no library): one sheet with the table, one that says where it comes from.
/// Every text is an inline string, which no table program calculates.
/// </summary>
public static class ExcelFile
{
    public const string Type = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Links = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Package = "http://schemas.openxmlformats.org/package/2006/";
    private const int LongestText = 32_767;
    private const int FirstYear = 1901;

    /// <param name="about">What stands on the last sheet, line by line.</param>
    public static byte[] Write(IReadOnlyList<(string Name, TileSheet Sheet)> sheets, IReadOnlyList<(string Name, string Text)> about)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        ArgumentNullException.ThrowIfNull(about);
        var styles = new Styles();
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
        {
            var titles = Titles(sheets.Select(x => x.Name));
            for (var i = 0; i < sheets.Count; i++)
            {
                Part(zip, $"xl/worksheets/sheet{i + 1}.xml", xml => Table(xml, sheets[i].Sheet, styles));
            }

            Part(zip, $"xl/worksheets/sheet{titles.Count}.xml", xml => About(xml, about));
            Part(zip, "xl/styles.xml", styles.Write);
            Part(zip, "xl/workbook.xml", xml =>
            {
                xml.WriteStartElement("workbook", Main);
                xml.WriteAttributeString("xmlns", "r", null, Links);
                xml.WriteStartElement("sheets", Main);
                for (var i = 0; i < titles.Count; i++)
                {
                    xml.WriteStartElement("sheet", Main);
                    xml.WriteAttributeString("name", titles[i]);
                    xml.WriteAttributeString("sheetId", $"{i + 1}");
                    xml.WriteAttributeString("id", Links, $"rId{i + 1}");
                    xml.WriteEndElement();
                }

                xml.WriteEndElement();
                xml.WriteEndElement();
            });
            Relations(zip, "xl/_rels/workbook.xml.rels", [.. titles.Select((_, i) => ("worksheet", $"worksheets/sheet{i + 1}.xml")), ("styles", "styles.xml")]);
            Relations(zip, "_rels/.rels", ("officeDocument", "xl/workbook.xml"));
            Part(zip, "[Content_Types].xml", xml =>
            {
                xml.WriteStartElement("Types", Package + "content-types");
                foreach (var (element, key, value, type) in new[]
                {
                    ("Default", "Extension", "rels", "application/vnd.openxmlformats-package.relationships+xml"), ("Default", "Extension", "xml", "application/xml"), ("Override", "PartName", "/xl/workbook.xml", Type + ".main+xml"),
                    ("Override", "PartName", "/xl/styles.xml", Kind("styles")),
                }.Concat(titles.Select((_, i) => ("Override", "PartName", $"/xl/worksheets/sheet{i + 1}.xml", Kind("worksheet")))))
                {
                    xml.WriteStartElement(element, Package + "content-types");
                    xml.WriteAttributeString(key, value);
                    xml.WriteAttributeString("ContentType", type);
                    xml.WriteEndElement();
                }

                xml.WriteEndElement();
            });
        }

        return file.ToArray();

        static string Kind(string part) => $"application/vnd.openxmlformats-officedocument.spreadsheetml.{part}+xml";
    }

    private static void Table(XmlWriter xml, TileSheet sheet, Styles styles)
    {
        xml.WriteStartElement("worksheet", Main);
        xml.WriteStartElement("sheetViews", Main);
        xml.WriteStartElement("sheetView", Main);
        xml.WriteAttributeString("workbookViewId", "0");
        xml.WriteStartElement("pane", Main);
        foreach (var (key, value) in new[] { ("ySplit", "1"), ("topLeftCell", "A2"), ("activePane", "bottomLeft"), ("state", "frozen") })
        {
            xml.WriteAttributeString(key, value);
        }

        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();
        Widths(xml, sheet.Columns.Select((x, i) => sheet.Rows.Take(300).Select(y => Wide(y[i], x)).Append(x.Name.Length + 4).Max()));
        xml.WriteStartElement("sheetData", Main);
        Row(xml, 1, sheet.Columns.Select(x => ((object?)x.Name, Styles.Head)));
        var line = 2;
        foreach (var row in sheet.Rows)
        {
            Row(xml, line++, row.Select((x, i) => x is SheetCell one ? (one.Value, styles.Of(new SheetColumn("", one.Measure), one.Value, false)) : (x, styles.Of(sheet.Columns[i], x, false))));
        }

        if (sheet.Total is { } total)
        {
            Row(xml, line++, total.Select((x, i) => (x, styles.Of(sheet.Columns[i], x, true))));
        }

        if (sheet.Cut)
        {
            Row(xml, line, [(PageTexts.Get("File.Cut", sheet.Rows.Count.ToString("N0", Cells.Culture)), 0)]);
        }

        xml.WriteEndElement();
        if (sheet.Rows.Count > 0)
        {
            xml.WriteStartElement("autoFilter", Main);
            xml.WriteAttributeString("ref", $"A1:{Column(sheet.Columns.Count - 1)}{sheet.Rows.Count + 1}");
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
    }

    private static void About(XmlWriter xml, IReadOnlyList<(string Name, string Text)> about)
    {
        xml.WriteStartElement("worksheet", Main);
        Widths(xml, [22, 80]);
        xml.WriteStartElement("sheetData", Main);
        for (var i = 0; i < about.Count; i++)
        {
            Row(xml, i + 1, [(about[i].Name, Styles.Strong), (about[i].Text, Styles.Long)]);
        }

        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void Row(XmlWriter xml, int line, IEnumerable<(object? Value, int Style)> cells)
    {
        xml.WriteStartElement("row", Main);
        xml.WriteAttributeString("r", line.ToString(CultureInfo.InvariantCulture));
        var at = 0;
        foreach (var (value, style) in cells)
        {
            var place = Column(at++) + line.ToString(CultureInfo.InvariantCulture);
            if (value is null)
            {
                continue;
            }

            xml.WriteStartElement("c", Main);
            xml.WriteAttributeString("r", place);
            var number = value switch
            {
                decimal exact => exact.ToString(CultureInfo.InvariantCulture),
                long whole when Math.Abs(whole) < 1_000_000_000_000_000 => whole.ToString(CultureInfo.InvariantCulture), // Excel knows fifteen places, a longer number stays a text
                DateOnly day when day.Year >= FirstYear => (day.DayNumber - Epoch).ToString(CultureInfo.InvariantCulture),
                DateTime moment when moment.Year >= FirstYear => (moment.Date.Subtract(DateTime.MinValue).TotalDays - Epoch + moment.TimeOfDay.TotalDays).ToString("0.##########", CultureInfo.InvariantCulture),
                bool yes => yes ? "1" : "0",
                _ => null,
            };
            var text = number is null ? Clean(value as string ?? Cells.Text(value)) : null;
            var look = text is not null && style is not (Styles.Head or Styles.Strong or Styles.Long) ? CsvFile.LooksLikeFormula(text) ? Styles.Quoted : style : style;
            if (look != 0)
            {
                xml.WriteAttributeString("s", look.ToString(CultureInfo.InvariantCulture));
            }

            if (text is null)
            {
                if (value is bool)
                {
                    xml.WriteAttributeString("t", "b");
                }

                xml.WriteElementString("v", Main, number);
            }
            else
            {
                xml.WriteAttributeString("t", "inlineStr");
                xml.WriteStartElement("is", Main);
                xml.WriteStartElement("t", Main);
                xml.WriteAttributeString("xml", "space", null, "preserve");
                xml.WriteString(text);
                xml.WriteEndElement();
                xml.WriteEndElement();
            }

            xml.WriteEndElement();
        }

        xml.WriteEndElement();
    }

    /// <summary>Excel counts the days so that the 1st of March 1900 is 61.</summary>
    private static readonly int Epoch = new DateOnly(1899, 12, 30).DayNumber;

    private static void Widths(XmlWriter xml, IEnumerable<int> widths)
    {
        xml.WriteStartElement("cols", Main);
        var at = 1;
        foreach (var width in widths)
        {
            xml.WriteStartElement("col", Main);
            xml.WriteAttributeString("min", at.ToString(CultureInfo.InvariantCulture));
            xml.WriteAttributeString("max", at++.ToString(CultureInfo.InvariantCulture));
            xml.WriteAttributeString("width", Math.Clamp(width + 2, 9, width == 80 ? 82 : 60).ToString(CultureInfo.InvariantCulture));
            xml.WriteAttributeString("customWidth", "1");
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
    }

    private static int Wide(object? value, SheetColumn column) => value is null ? 0 : value is SheetCell one ? Wide(one.Value, new SheetColumn("", one.Measure)) : column.Measure is { } measure && value is decimal ? Cells.Number(measure with { Format = measure.Format == NumberFormat.Compact ? NumberFormat.Thousands : measure.Format }, value).Length : Cells.Text(value).Length;

    /// <summary>What XML cannot hold goes, and a cell has an end.</summary>
    private static string Clean(string text)
    {
        var kept = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length && kept.Length < LongestText - 1; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                kept.Append(text[i]).Append(text[++i]);
            }
            else if (XmlConvert.IsXmlChar(text[i]))
            {
                kept.Append(text[i]);
            }
        }

        return kept.ToString();
    }

    /// <summary>Every name once, and the last one is the sheet about the file.</summary>
    private static List<string> Titles(IEnumerable<string> names)
    {
        const string About = "Info";
        var titles = new List<string>();
        foreach (var name in names)
        {
            var title = SheetName(name, "MatBi");
            for (var i = 2; title.Equals(About, StringComparison.OrdinalIgnoreCase) || titles.Contains(title, StringComparer.OrdinalIgnoreCase); i++)
            {
                var number = $" ({i})";
                title = SheetName(name, "MatBi") is var whole && whole.Length + number.Length > 31 ? whole[..(31 - number.Length)].TrimEnd() + number : whole + number;
            }

            titles.Add(title);
        }

        return [.. titles, About];
    }

    private static string SheetName(string name, string otherwise)
    {
        var kept = new string([.. name.Where(x => !char.IsControl(x) && !"[]:*?/\\".Contains(x, StringComparison.Ordinal))]).Trim().Trim('\'');
        return kept.Length == 0 ? otherwise : kept.Length > 31 ? kept[..30].TrimEnd() + "…" : kept;
    }

    private static string Column(int at) => at < 26 ? ((char)('A' + at)).ToString() : Column(at / 26 - 1) + (char)('A' + at % 26);

    private static void Part(ZipArchive zip, string path, Action<XmlWriter> write)
    {
        using var stream = zip.CreateEntry(path, CompressionLevel.Fastest).Open();
        using var xml = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
        xml.WriteStartDocument(true);
        write(xml);
        xml.WriteEndDocument();
    }

    private static void Relations(ZipArchive zip, string path, params (string Kind, string To)[] links) => Part(zip, path, xml =>
    {
        xml.WriteStartElement("Relationships", Package + "relationships");
        for (var i = 0; i < links.Length; i++)
        {
            xml.WriteStartElement("Relationship", Package + "relationships");
            xml.WriteAttributeString("Id", $"rId{i + 1}");
            xml.WriteAttributeString("Type", $"{Links}/{links[i].Kind}");
            xml.WriteAttributeString("Target", links[i].To);
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
    });

    /// <summary>The looks of the cells. They are made while the table is written.</summary>
    private sealed class Styles
    {
        public const int Head = 1;
        public const int Strong = 2;
        public const int Long = 3;
        public const int Quoted = 4;
        private const int FirstFormat = 164;
        private readonly List<string> _formats = [];
        private readonly List<(int Format, bool Bold)> _looks = [];
        private readonly string _day = PageTexts.Language == Languages.German ? "dd.mm.yyyy" : "yyyy-mm-dd";

        /// <summary>A kind of value looks the same in all of its cells.</summary>
        public int Of(SheetColumn column, object? value, bool bold)
        {
            var format = Code(column, value);
            if (!_formats.Contains(format))
            {
                _formats.Add(format);
            }

            var look = (_formats.IndexOf(format), bold);
            if (!_looks.Contains(look))
            {
                _looks.Add(look);
            }

            return Quoted + 1 + _looks.IndexOf(look);
        }

        /// <summary>The notation is the one of the file format; the program shows it in its own language.</summary>
        private string Code(SheetColumn column, object? value)
        {
            if (value is DateOnly { Year: < FirstYear } or DateTime { Year: < FirstYear })
            {
                return ""; // Excel knows no such day, it stands there as a text
            }

            if (value is DateTime)
            {
                return _day + " hh:mm";
            }

            if (value is DateOnly)
            {
                return column.Grain switch { TimeGranularity.Month => "mmm yyyy", TimeGranularity.Year => "yyyy", _ => _day };
            }

            if (column.Measure is not { } measure || value is not decimal)
            {
                return "";
            }

            var places = measure.Decimals > 0 ? "." + new string('0', Math.Min(measure.Decimals, 6)) : "";
            var sign = new string([.. (string.IsNullOrWhiteSpace(measure.Currency) ? "€" : measure.Currency.Trim()).Where(x => x is not '"' && !char.IsControl(x))]);
            return measure.Format switch { NumberFormat.Percent => "0" + places + "\\ %", NumberFormat.Currency => $"#,##0{places}\\ \"{sign}\"", _ => "#,##0" + places };
        }

        public void Write(XmlWriter xml)
        {
            xml.WriteStartElement("styleSheet", Main);
            var formats = _formats.Select((x, i) => (Code: x, Id: FirstFormat + i)).Where(x => x.Code.Length > 0).ToList();
            if (formats.Count > 0)
            {
                List(xml, "numFmts", formats.Count, () =>
                {
                    foreach (var (code, id) in formats)
                    {
                        One(xml, "numFmt", ("numFmtId", $"{id}"), ("formatCode", code));
                    }
                });
            }

            List(xml, "fonts", 2, () =>
            {
                Font(xml, false);
                Font(xml, true);
            });
            List(xml, "fills", 3, () =>
            {
                Fill(xml, "none", null);
                Fill(xml, "gray125", null);
                Fill(xml, "solid", "FFEDEBFE");
            });
            List(xml, "borders", 1, () =>
            {
                xml.WriteStartElement("border", Main);
                foreach (var side in new[] { "left", "right", "top", "bottom", "diagonal" })
                {
                    One(xml, side);
                }

                xml.WriteEndElement();
            });
            List(xml, "cellStyleXfs", 1, () => One(xml, "xf", ("numFmtId", "0"), ("fontId", "0"), ("fillId", "0"), ("borderId", "0")));
            List(xml, "cellXfs", 5 + _looks.Count, () =>
            {
                Look(xml, 0, 0, 0);
                Look(xml, 0, 1, 2);
                Look(xml, 0, 1, 0, top: true);
                Look(xml, 0, 0, 0, wrap: true);
                Look(xml, 0, 0, 0, quoted: true);
                foreach (var (format, bold) in _looks)
                {
                    Look(xml, _formats[format].Length > 0 ? FirstFormat + format : 0, bold ? 1 : 0, 0);
                }
            });
            xml.WriteEndElement();
        }

        private static void List(XmlWriter xml, string name, int count, Action content)
        {
            xml.WriteStartElement(name, Main);
            xml.WriteAttributeString("count", count.ToString(CultureInfo.InvariantCulture));
            content();
            xml.WriteEndElement();
        }

        private static void One(XmlWriter xml, string name, params (string Key, string Value)[] attributes)
        {
            xml.WriteStartElement(name, Main);
            foreach (var (key, value) in attributes)
            {
                xml.WriteAttributeString(key, value);
            }

            xml.WriteEndElement();
        }

        private static void Font(XmlWriter xml, bool bold)
        {
            xml.WriteStartElement("font", Main);
            if (bold)
            {
                One(xml, "b");
            }

            One(xml, "sz", ("val", "11"));
            One(xml, "name", ("val", "Calibri"));
            xml.WriteEndElement();
        }

        private static void Fill(XmlWriter xml, string pattern, string? colour)
        {
            xml.WriteStartElement("fill", Main);
            xml.WriteStartElement("patternFill", Main);
            xml.WriteAttributeString("patternType", pattern);
            if (colour is not null)
            {
                One(xml, "fgColor", ("rgb", colour));
            }

            xml.WriteEndElement();
            xml.WriteEndElement();
        }

        private static void Look(XmlWriter xml, int format, int font, int fill, bool quoted = false, bool wrap = false, bool top = false)
        {
            xml.WriteStartElement("xf", Main);
            foreach (var (key, value) in new[] { ("numFmtId", format), ("fontId", font), ("fillId", fill), ("borderId", 0), ("xfId", 0) })
            {
                xml.WriteAttributeString(key, value.ToString(CultureInfo.InvariantCulture));
            }

            foreach (var (key, on) in new[] { ("quotePrefix", quoted), ("applyNumberFormat", format > 0), ("applyFont", font > 0), ("applyFill", fill > 0), ("applyAlignment", wrap || top) })
            {
                if (on)
                {
                    xml.WriteAttributeString(key, "1");
                }
            }

            if (wrap || top)
            {
                One(xml, "alignment", wrap ? [("vertical", "top"), ("wrapText", "1")] : [("vertical", "top")]);
            }

            xml.WriteEndElement();
        }
    }
}
