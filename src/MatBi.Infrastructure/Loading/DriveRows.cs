using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Data;

namespace MatBi.Infrastructure.Loading;

/// <summary>A source that can say, before it is read, whether it is the same as the last time.</summary>
internal interface IStampedSource
{
    string Stamp { get; }
}

/// <summary>
/// A CSV or Excel file in a MatDrive, or all of them in one folder as one table: the columns of all files, and one more with the name of the file. What it is stands
/// there at once, the content only comes when it is read. The files on the disk go with the source.
/// </summary>
internal sealed class DriveRows : RowSource, IStampedSource
{
    private const int MostFiles = 200;

    /// <summary>The name of the column with the name of the file, as the source has it.</summary>
    private const string FileColumn = "@file";
    private readonly DriveClient _drive;
    private readonly DrivePlace _place;
    private readonly SourceSettings _settings;
    private readonly ReadSettings _read;
    private readonly Func<string> _newFile;
    private readonly IReadOnlyList<DriveItem> _files;
    private readonly List<(string Name, string Path, RowSource Rows)> _here = [];

    private DriveRows(DriveClient drive, DrivePlace place, SourceSettings settings, ReadSettings read, Func<string> newFile, IReadOnlyList<DriveItem> files)
    {
        (_drive, _place, _settings, _read, _newFile, _files) = (drive, place, settings, read, newFile, files);
        var what = new { read, settings.DriveFolder, Files = files.Select(x => new { x.Id, x.Name, Version = x.ETag ?? $"{x.Size}/{x.ModifiedAt:O}" }) };
        Stamp = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(what)));
    }

    public string Stamp { get; }

    /// <summary>Looks what lies there now.</summary>
    public static async Task<DriveRows> FindAsync(DriveClient drive, DrivePlace place, SourceSettings settings, ReadSettings read, Func<string> newFile, CancellationToken cancel) =>
        new(drive, place, settings, read, newFile, settings.DriveFolder ? await FilesAsync(drive, place, settings.DriveItem, cancel) : [await drive.ItemAsync(place, settings.DriveItem ?? 0, cancel)]);

    /// <summary>The files of a folder MatBi can read, by name. Not those in folders below it.</summary>
    /// <exception cref="RuleException">There are none, or too many.</exception>
    public static async Task<IReadOnlyList<DriveItem>> FilesAsync(DriveClient drive, DrivePlace place, long? folder, CancellationToken cancel)
    {
        if (folder is { } id && !(await drive.ItemAsync(place, id, cancel)).IsFolder)
        {
            throw new RuleException("Load.Drive.Gone");
        }

        var files = new List<DriveItem>();
        for (var offset = 0; ; offset += DriveClient.Page)
        {
            var page = await drive.ListAsync(place, folder, offset, cancel);
            files.AddRange((page.Items ?? []).Where(x => x.IsData && !x.IsTrashed));
            if (files.Count > MostFiles)
            {
                throw new RuleException("Load.Drive.TooManyFiles", null, MostFiles);
            }

            if (page.Items is not { Count: > 0 } || offset + page.Items.Count >= page.Total)
            {
                return files.Count > 0 ? [.. files.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Id)] : throw new RuleException("Load.Drive.NoFiles");
            }
        }
    }

    public override async Task<RowReader> OpenAsync(CancellationToken cancel)
    {
        await LoadAsync(cancel);
        return _settings.DriveFolder ? await FolderReader.OpenAsync([.. _here.Select(x => (x.Name, x.Rows))], FileColumn, _settings.Language == Languages.English ? "File" : "Datei", cancel) : await _here[0].Rows.OpenAsync(cancel);
    }

    /// <summary>The sheets of a workbook. Null for everything else.</summary>
    public async Task<IReadOnlyList<string>?> SheetsAsync(CancellationToken cancel)
    {
        if (_settings.DriveFolder || !System.IO.Path.GetExtension(_files[0].Name).StartsWith(".xls", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        await LoadAsync(cancel);
        return ExcelRows.Is(_here[0].Path) ? ExcelRows.Sheets(_here[0].Path) : null;
    }

    public override async ValueTask DisposeAsync()
    {
        foreach (var (_, path, rows) in _here)
        {
            await rows.DisposeAsync();
            File.Delete(path);
        }

        _here.Clear();
    }

    private async Task LoadAsync(CancellationToken cancel)
    {
        var left = Limits.Upload - _here.Sum(x => new FileInfo(x.Path).Length);
        foreach (var file in _files.Skip(_here.Count))
        {
            var path = _newFile();
            try
            {
                await _drive.DownloadAsync(_place, file.Id, path, Math.Min(left, Limits.Download), cancel);
                left -= new FileInfo(path).Length;
                _here.Add((file.Name, path, ExcelRows.Is(path) ? new ExcelRows(path, _read) : new CsvRows(path, _read)));
            }
            catch
            {
                File.Delete(path);
                throw;
            }
        }
    }

    /// <summary>One file after the other. A column a file does not have is empty there.</summary>
    private sealed class FolderReader(IReadOnlyList<(string Name, RowSource Rows)> files) : RowReader
    {
        private int _next;
        private RowReader? _file;
        private int[] _places = [];

        public static async Task<RowReader> OpenAsync(IReadOnlyList<(string Name, RowSource Rows)> files, string column, string label, CancellationToken cancel)
        {
            var names = new List<string>();
            foreach (var (_, rows) in files)
            {
                await using var reader = await rows.OpenAsync(cancel);
                names.AddRange(reader.Columns.Select(x => x.Name).Where(x => !names.Contains(x, StringComparer.OrdinalIgnoreCase)));
            }

            return names.Count >= Limits.Columns ? throw new RuleException("Load.TooManyColumns", null, Limits.Columns)
                : new FolderReader(files) { Columns = [.. names.Select(x => new ReadColumn(x, null)), new ReadColumn(column, ColumnType.Text) { Label = label }] };
        }

        public override async ValueTask<bool> NextAsync(CancellationToken cancel)
        {
            while (true)
            {
                if (_file is null)
                {
                    if (_next == files.Count)
                    {
                        return false;
                    }

                    _file = await files[_next++].Rows.OpenAsync(cancel);
                    var here = _file.Columns.Select(x => x.Name).ToList();
                    _places = [.. Columns.SkipLast(1).Select(x => here.FindIndex(y => y.Equals(x.Name, StringComparison.OrdinalIgnoreCase)))];
                }

                if (await _file.NextAsync(cancel))
                {
                    Row = _file.Row;
                    return true;
                }

                await DisposeAsync();
            }
        }

        public override object? Value(int column) => column == _places.Length ? files[_next - 1].Name : _places[column] is >= 0 and var place ? _file!.Value(place) : null;

        public override async ValueTask DisposeAsync()
        {
            if (_file is not null)
            {
                await _file.DisposeAsync();
                _file = null;
            }
        }
    }
}
