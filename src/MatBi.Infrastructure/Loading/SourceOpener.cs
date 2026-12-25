using MatBi.Core;
using MatBi.Core.Configuration;
using MatBi.Core.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace MatBi.Infrastructure.Loading;

/// <summary>Makes the rows of a source readable, whatever kind it is. The only place that opens the secret of a source.</summary>
internal sealed class SourceOpener(IOptions<MatBiOptions> options, IDataProtectionProvider protection, IHttpClientFactory http, MatAppClient apps, DriveClient drive)
{
    public const string Client = "matbi.source";
    private const string Purpose = "MatBi.DataSource";
    private const string Between = "MatBi.DataSource.Form";

    public string Protect(string secret) => protection.CreateProtector(Purpose).Protect(secret);

    /// <summary>A secret on its way through a page and back, for an hour: after a test nobody has to type it again, and the page never shows it.</summary>
    public string Seal(string secret) => protection.CreateProtector(Between).ToTimeLimitedDataProtector().Protect(secret, TimeSpan.FromHours(1));

    public string? Unseal(string? text)
    {
        try
        {
            return string.IsNullOrEmpty(text) ? null : protection.CreateProtector(Between).ToTimeLimitedDataProtector().Unprotect(text);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    public string NewFile() => Path.Combine(Directory.CreateDirectory(options.Value.FilesPath).FullName, Guid.NewGuid().ToString("N"));

    public string FilePath(string? stored) => Path.Combine(options.Value.FilesPath, Path.GetFileName(stored ?? "-"));

    public async Task<RowSource> OpenAsync(DataSource source, ReadSettings read, CancellationToken cancel) => source.Kind switch
    {
        SourceKind.File => File(source, read),
        SourceKind.Web => new WebRows(await LoadAsync(source, cancel), read),
        SourceKind.App => new AppRows(apps, Place(source), read.Table),
        SourceKind.Drive => await DriveAsync(source, read, cancel),
        _ => new DatabaseRows(source.Kind, source.Settings, Secret(source), read),
    };

    /// <summary>What can be chosen: the tables of a database, the sheets of a workbook. Null when there is nothing to choose.</summary>
    public async Task<IReadOnlyList<string>?> PartsAsync(DataSource source, CancellationToken cancel) => source.Kind switch
    {
        SourceKind.File when Known(source) is var path => ExcelRows.Is(path) ? ExcelRows.Sheets(path) : null,
        SourceKind.Web => null,
        SourceKind.Drive => await SheetsAsync(source, cancel),
        SourceKind.App => [.. (await apps.SchemaAsync(Place(source), cancel)).Tables.Select(x => x.Name)],
        _ => await new DatabaseRows(source.Kind, source.Settings, Secret(source), new ReadSettings()).TablesAsync(cancel),
    };

    /// <summary>The other Mat app of a source, with the token it gave.</summary>
    public AppPlace Place(DataSource source)
    {
        var name = source.Settings.AppName ?? source.Name;
        return new AppPlace(source.Settings.Url!, name, Secret(source) ?? throw new RuleException("Load.App.Withdrawn", null, name), source.Settings.Language ?? Languages.German);
    }

    private async Task<DriveRows> DriveAsync(DataSource source, ReadSettings read, CancellationToken cancel) =>
        await DriveRows.FindAsync(drive, await drive.PlaceAsync(source.DriveLinkId, cancel), source.Settings, read, NewFile, cancel);

    private async Task<IReadOnlyList<string>?> SheetsAsync(DataSource source, CancellationToken cancel)
    {
        await using var rows = await DriveAsync(source, new ReadSettings(), cancel);
        return await rows.SheetsAsync(cancel);
    }

    private async Task<string> LoadAsync(DataSource source, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromMinutes(10));
        try
        {
            using var client = http.CreateClient(Client);
            return await WebFile.LoadAsync(client, source.Settings, Secret(source), limit.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new RuleException("Load.NoAnswer");
        }
    }

    private string? Secret(DataSource source)
    {
        try
        {
            return source.ProtectedSecret is null ? null : protection.CreateProtector(Purpose).Unprotect(source.ProtectedSecret);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            throw new RuleException("Load.SecretLost");
        }
    }

    private string Known(DataSource source) => FilePath(source.Settings.StoredFile) is var path && System.IO.File.Exists(path) ? path : throw new RuleException("Load.NoFile");

    private RowSource File(DataSource source, ReadSettings read) => Known(source) is var path && ExcelRows.Is(path) ? new ExcelRows(path, read) : new CsvRows(path, read);
}
