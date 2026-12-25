using System.IO.Compression;
using System.Text;
using ExcelDataReader;
using ExcelDataReader.Exceptions;
using MatBi.Core;
using MatBi.Core.Data;

namespace MatBi.Infrastructure.Loading;

/// <summary>A sheet of an Excel file. The first line that is not empty holds the names.</summary>
internal sealed class ExcelRows(string path, ReadSettings read) : RowSource
{
    /// <summary>A workbook is a packed folder. Nobody needs one that unpacks to more.</summary>
    private const long MostUnpacked = 2L * 1024 * 1024 * 1024;

    static ExcelRows() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static bool Is(string path)
    {
        Span<byte> start = stackalloc byte[4];
        using var file = File.OpenRead(path);
        return file.ReadAtLeast(start, 4, false) == 4 && (start is [0x50, 0x4B, 3, 4] or [0xD0, 0xCF, 0x11, 0xE0]);
    }

    public static IReadOnlyList<string> Sheets(string path)
    {
        using var reader = Open(path);
        var names = new List<string>();
        do
        {
            names.Add(reader.Name);
        }
        while (reader.NextResult());
        return names;
    }

    public override Task<RowReader> OpenAsync(CancellationToken cancel) => Task.FromResult<RowReader>(new SheetReader(Open(path), read, cancel));

    private static IExcelDataReader Open(string path)
    {
        try
        {
            using (var file = File.OpenRead(path))
            {
                if (file.ReadByte() == 0x50)
                {
                    file.Position = 0;
                    using var zip = new ZipArchive(file, ZipArchiveMode.Read);
                    if (zip.Entries.Sum(x => x.Length) > MostUnpacked)
                    {
                        throw new RuleException("Load.TooLarge", null, MostUnpacked / 1024 / 1024);
                    }
                }
            }

            return ExcelReaderFactory.CreateReader(File.OpenRead(path), new ExcelReaderConfiguration { LeaveOpen = false });
        }
        catch (Exception ex) when (ex is ExcelReaderException or InvalidDataException or NotSupportedException)
        {
            throw new RuleException("Load.NoWorkbook");
        }
    }

    private sealed class SheetReader : RowReader
    {
        private readonly IExcelDataReader _reader;
        private bool _held;

        public SheetReader(IExcelDataReader reader, ReadSettings read, CancellationToken cancel)
        {
            _reader = reader;
            try
            {
                while (!string.IsNullOrEmpty(read.Sheet) && reader.Name != read.Sheet)
                {
                    if (!reader.NextResult())
                    {
                        throw new RuleException("Load.NoSheet", null, read.Sheet);
                    }
                }

                if (!Next(cancel))
                {
                    throw new RuleException("Load.Empty");
                }

                var width = Enumerable.Range(0, reader.FieldCount).Last(x => !IsEmpty(x)) + 1;
                Columns = [.. Names(Enumerable.Range(0, width).Select(x => read.NoHeader ? null : reader.GetValue(x) is { } name ? Values.Text(name) : null)).Select(x => new ReadColumn(x, null))];
                _held = read.NoHeader;
            }
            catch
            {
                reader.Dispose();
                throw;
            }
        }

        public override ValueTask<bool> NextAsync(CancellationToken cancel)
        {
            if (!_held && !Next(cancel))
            {
                return ValueTask.FromResult(false);
            }

            _held = false;
            for (var i = Columns.Count; i < _reader.FieldCount; i++)
            {
                if (!IsEmpty(i))
                {
                    throw new RuleException("Load.TooManyValues", null, Row);
                }
            }

            return ValueTask.FromResult(true);
        }

        public override object? Value(int column) => column < _reader.FieldCount ? _reader.GetValue(column) switch { TimeSpan time => time.ToString(), var value => value } : null;

        public override ValueTask DisposeAsync()
        {
            _reader.Dispose();
            return ValueTask.CompletedTask;
        }

        private bool Next(CancellationToken cancel)
        {
            while (_reader.Read())
            {
                cancel.ThrowIfCancellationRequested();
                Row++;
                if (Enumerable.Range(0, _reader.FieldCount).Any(x => !IsEmpty(x)))
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsEmpty(int column) => _reader.GetValue(column) is null or "";
    }
}
