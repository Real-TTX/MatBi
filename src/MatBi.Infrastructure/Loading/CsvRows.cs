using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using MatBi.Core;
using MatBi.Core.Data;

namespace MatBi.Infrastructure.Loading;

/// <summary>A CSV file on the disk. MatBi finds out the separator and whether it is UTF-8 or the old Windows alphabet.</summary>
internal sealed class CsvRows(string path, ReadSettings read) : RowSource
{
    private Encoding? _encoding;
    private string? _separator;

    public override async Task<RowReader> OpenAsync(CancellationToken cancel)
    {
        _encoding ??= await EncodingAsync(path, cancel);
        _separator ??= string.IsNullOrEmpty(read.Separator) ? await SeparatorAsync(path, _encoding, cancel) : read.Separator;
        return await CsvReader.OpenAsync(new StreamReader(path, _encoding), _separator, read.NoHeader);
    }

    private static async Task<Encoding> EncodingAsync(string path, CancellationToken cancel)
    {
        var strict = new UTF8Encoding(false, true);
        try
        {
            using var reader = new StreamReader(path, strict, true, 1 << 16);
            var buffer = new char[1 << 16];
            while (await reader.ReadAsync(buffer, cancel) > 0)
            {
            }

            return reader.CurrentEncoding;
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1252);
        }
    }

    /// <summary>The sign that splits the first lines into the most values, the same number in every line.</summary>
    private static async Task<string> SeparatorAsync(string path, Encoding encoding, CancellationToken cancel)
    {
        var (best, most) = (";", 1);
        foreach (var candidate in (string[])[";", "\t", ",", "|"])
        {
            using var reader = new StreamReader(path, encoding);
            using var parser = new CsvParser(reader, Configuration(candidate));
            var (count, lines) = (0, 0);
            while (lines < 20 && await parser.ReadAsync().WaitAsync(cancel))
            {
                if (parser.Count == 1 && string.IsNullOrWhiteSpace(parser[0]))
                {
                    continue;
                }

                count = lines == 0 || count == parser.Count ? parser.Count : 0;
                if (count == 0)
                {
                    break;
                }

                lines++;
            }

            if (count > most)
            {
                (best, most) = (candidate, count);
            }
        }

        return best;
    }

    private static CsvConfiguration Configuration(string separator) =>
        new(CultureInfo.InvariantCulture) { Delimiter = separator, BadDataFound = null, MissingFieldFound = null, IgnoreBlankLines = true, MaxFieldSize = 10_000_000 };

    private sealed class CsvReader : RowReader
    {
        private readonly StreamReader _file;
        private readonly CsvParser _parser;
        private bool _held;

        private CsvReader(StreamReader file, string separator) => (_file, _parser) = (file, new CsvParser(file, Configuration(separator)));

        public static async Task<RowReader> OpenAsync(StreamReader file, string separator, bool noHeader)
        {
            var reader = new CsvReader(file, separator);
            if (!await reader._parser.ReadAsync())
            {
                await reader.DisposeAsync();
                throw new RuleException("Load.Empty");
            }

            reader.Columns = [.. Names(noHeader ? new string?[reader._parser.Count] : reader._parser.Record!).Select(x => new ReadColumn(x, null))];
            reader._held = noHeader;
            return reader;
        }

        public override async ValueTask<bool> NextAsync(CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (!_held && !await _parser.ReadAsync())
            {
                return false;
            }

            _held = false;
            Row = _parser.RawRow;
            for (var i = Columns.Count; i < _parser.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(_parser[i]))
                {
                    throw new RuleException("Load.TooManyValues", null, Row);
                }
            }

            return true;
        }

        public override object? Value(int column) => column < _parser.Count && _parser[column] is { Length: > 0 } text ? text : null;

        public override ValueTask DisposeAsync()
        {
            _parser.Dispose();
            _file.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
