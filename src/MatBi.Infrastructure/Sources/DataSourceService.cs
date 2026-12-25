using System.Text.RegularExpressions;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Loading;
using MatBi.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Sources;

/// <summary>A source as its page shows it. The secret is never part of it.</summary>
public sealed record SourceView(long Id, string Name, SourceKind Kind, SourceSettings Settings, bool HasSecret, int Imports, uint Version, DateTime ChangedAt);

/// <summary>What the form of a source sends. An empty secret keeps the stored one.</summary>
public sealed record SourceForm(string? Name, SourceKind Kind, SourceSettings Settings, string? Secret, uint Version, string? FileName = null, Stream? File = null, string? SealedSecret = null);

/// <summary>The first rows as they would come in.</summary>
public sealed record Preview(IReadOnlyList<(string Name, ColumnType Type)> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows);

/// <summary>Sources of data. Whoever may change a workspace may see and change them; for everybody else they do not exist or are forbidden.</summary>
public sealed partial class DataSourceService(MatBiDbContext db, WorkspaceService workspaces, IServiceProvider services)
{
    private const int PreviewRows = 20;
    private const int PreviewLooksAt = 1000;
    private readonly SourceOpener _opener = (SourceOpener)services.GetService(typeof(SourceOpener))!;

    public async Task<IReadOnlyList<SourceView>> ListAsync(Person person, long workspace, CancellationToken cancel = default)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        return await View(db.DataSources.Where(x => x.WorkspaceId == workspace)).ToListAsync(cancel);
    }

    public async Task<SourceView> OpenAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        return await View(db.DataSources.Where(x => x.WorkspaceId == workspace && x.Id == id)).SingleOrDefaultAsync(cancel) ?? throw new NotFoundException();
    }

    /// <summary>Makes a source (id 0) or changes one. The kind of a source never changes.</summary>
    public async Task<long> SaveAsync(Person person, long workspace, long id, SourceForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(form);
        var source = id == 0 ? await NewAsync(person, workspace, form.Kind, cancel) : await FindAsync(person, workspace, id, cancel);
        if (id != 0)
        {
            db.Entry(source).Property(x => x.Version).OriginalValue = form.Version;
        }

        source.Name = AccountService.ReadName(form.Name, most: Limits.Name);
        var before = source.Settings;
        if (source.Kind is not (SourceKind.App or SourceKind.Drive)) // there only the name is typed, the rest comes with the approval
        {
            source.Settings = Check(source.Kind, form.Settings) with { FileName = before.FileName, StoredFile = before.StoredFile };
            KeepSecret(source, before, Secret(form), id == 0);
        }

        string? stored = null;
        try
        {
            if (source.Kind == SourceKind.File && form.File is not null)
            {
                stored = await StoreAsync(form.File, form.FileName, cancel);
                source.Settings = new SourceSettings { FileName = Path.GetFileName(form.FileName), StoredFile = Path.GetFileName(stored) };
            }
            else if (source.Kind == SourceKind.File && before.StoredFile is null)
            {
                throw new RuleException("Rule.File", "File");
            }

            await db.SaveAsync(cancel);
        }
        catch when (stored is not null)
        {
            File.Delete(stored);
            throw;
        }

        if (stored is not null && before.StoredFile is not null)
        {
            Remove(before.StoredFile);
        }

        return source.Id;
    }

    /// <exception cref="RuleException">An import still uses it.</exception>
    public async Task DeleteAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        var source = await FindAsync(person, workspace, id, cancel);
        if (await db.Imports.AnyAsync(x => x.DataSourceId == id, cancel))
        {
            throw new RuleException("Rule.SourceInUse");
        }

        db.DataSources.Remove(source);
        await db.SaveAsync(cancel);
        if (source.Kind == SourceKind.App)
        {
            await AppSourceService.LeaveAsync(services, source, cancel);
        }

        if (source.Settings.StoredFile is { } stored)
        {
            Remove(stored);
        }
    }

    /// <summary>Tries the source as the form describes it, without saving anything.</summary>
    /// <exception cref="RuleException">It does not work, and why.</exception>
    public async Task TestAsync(Person person, long workspace, long id, SourceForm form, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(form);
        var stored = id == 0 ? await NewAsync(person, workspace, form.Kind, cancel, false) : await FindAsync(person, workspace, id, cancel);
        db.Entry(stored).State = EntityState.Detached;
        var before = stored.Settings;
        if (stored.Kind is not (SourceKind.File or SourceKind.App or SourceKind.Drive))
        {
            stored.Settings = Check(stored.Kind, form.Settings);
            KeepSecret(stored, before, Secret(form), id == 0);
        }

        await TryAsync(async limit =>
        {
            if (await _opener.PartsAsync(stored, limit) is null)
            {
                await using var rows = await _opener.OpenAsync(stored, new ReadSettings(), limit);
                await using var reader = await rows.OpenAsync(limit);
            }

            return 0;
        }, cancel);
    }

    /// <summary>The secret of a form in a shape the page may carry until it is sent again.</summary>
    public string? Seal(SourceForm form)
    {
        ArgumentNullException.ThrowIfNull(form);
        return Secret(form) is { Length: > 0 } secret ? _opener.Seal(secret) : null;
    }

    /// <summary>The tables of a database or the sheets of a workbook. Null when there is nothing to choose.</summary>
    public async Task<IReadOnlyList<string>?> PartsAsync(Person person, long workspace, long id, CancellationToken cancel = default)
    {
        var source = await FindAsync(person, workspace, id, cancel);
        return await TryAsync(limit => _opener.PartsAsync(source, limit), cancel);
    }

    /// <summary>The first rows with the types the first thousand suggest.</summary>
    public async Task<Preview> PreviewAsync(Person person, long workspace, long id, ReadSettings read, CancellationToken cancel = default)
    {
        var source = await FindAsync(person, workspace, id, cancel);
        return await TryAsync(async limit =>
        {
            await using var rows = await _opener.OpenAsync(source, read, limit);
            await using var reader = await rows.OpenAsync(limit);
            var recognisers = reader.Columns.Select(_ => new TypeRecogniser()).ToArray();
            var first = new List<object?[]>();
            for (var i = 0; i < PreviewLooksAt && await reader.NextAsync(limit); i++)
            {
                var row = new object?[recognisers.Length];
                for (var c = 0; c < row.Length; c++)
                {
                    recognisers[c].Add(row[c] = reader.Value(c));
                }

                if (first.Count < PreviewRows)
                {
                    first.Add(row);
                }
            }

            var types = reader.Columns.Select((x, c) => x.Type is { } known ? new Recognised(known, Notation.Automatic) : recognisers[c].Result).ToArray();
            return new Preview([.. reader.Columns.Select((x, c) => (x.Name, types[c].Type ?? ColumnType.Text))],
                [.. first.Select(row => (IReadOnlyList<object?>)[.. row.Select((x, c) => Values.TryRead(x, types[c].Type ?? ColumnType.Text, types[c].Notation, TimeZoneInfo.Utc, out var value) ? value : Values.Text(x!))])]);
        }, cancel);
    }

    /// <summary>A page waits a minute, not longer. What a driver says becomes a text for people.</summary>
    internal static async Task<T> TryAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromMinutes(1));
        try
        {
            return await work(limit.Token);
        }
        catch (Exception ex) when (!cancel.IsCancellationRequested)
        {
            throw limit.IsCancellationRequested ? new RuleException("Load.NoAnswer") : ImportRunner.Explain(ex);
        }
    }

    private static IQueryable<SourceView> View(IQueryable<DataSource> query, MatBiDbContext db) =>
        query.AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Id).Select(x => new SourceView(x.Id, x.Name, x.Kind, x.Settings, x.ProtectedSecret != null,
            db.Imports.Count(y => y.DataSourceId == x.Id), x.Version, x.UpdateDate));

    private IQueryable<SourceView> View(IQueryable<DataSource> query) => View(query, db);

    private async Task<DataSource> FindAsync(Person person, long workspace, long id, CancellationToken cancel)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        return await db.DataSources.SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == id, cancel) ?? throw new NotFoundException();
    }

    private async Task<DataSource> NewAsync(Person person, long workspace, SourceKind kind, CancellationToken cancel, bool add = true)
    {
        await workspaces.OpenAsync(person, workspace, WorkspaceLevel.Edit, cancel);
        var source = new DataSource { WorkspaceId = workspace, Kind = Enum.IsDefined(kind) && kind is not (SourceKind.App or SourceKind.Drive) ? kind : throw new RuleException("Rule.Choose", "Kind") };
        if (add)
        {
            db.DataSources.Add(source);
        }

        return source;
    }

    private string? Secret(SourceForm form) => string.IsNullOrEmpty(form.Secret) ? _opener.Unseal(form.SealedSecret) : form.Secret;

    private static SourceSettings Check(SourceKind kind, SourceSettings settings)
    {
        switch (kind)
        {
            case SourceKind.File:
                return new SourceSettings();
            case SourceKind.Web:
                var url = settings.Url?.Trim() ?? "";
                if (url.Length > 2000 || !Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https") || address.UserInfo.Length > 0)
                {
                    throw new RuleException("Rule.Url", "Url");
                }

                var header = settings.Header?.Trim();
                return string.IsNullOrEmpty(header) || HeaderName().IsMatch(header) ? new SourceSettings { Url = url, Header = string.IsNullOrEmpty(header) ? null : header }
                    : throw new RuleException("Rule.Header", "Header");
            default:
                var host = settings.Host?.Trim() ?? "";
                return new SourceSettings
                {
                    Host = Host().IsMatch(host) ? host : throw new RuleException("Rule.Host", "Host"),
                    Port = settings.Port is null or (> 0 and < 65536) ? settings.Port : throw new RuleException("Rule.Port", "Port"),
                    Database = AccountService.ReadText(settings.Database, "Database", 128) ?? throw new RuleException("Rule.Name", "Database"),
                    User = AccountService.ReadText(settings.User, "User", 128),
                    Encrypt = settings.Encrypt,
                    TrustCertificate = settings.Encrypt && settings.TrustCertificate,
                };
        }
    }

    /// <summary>A stored secret only goes to the place it was entered for. Whoever changes the place enters it again.</summary>
    private void KeepSecret(DataSource source, SourceSettings before, string? secret, bool isNew)
    {
        if (source.Kind == SourceKind.File)
        {
            return;
        }

        if (!string.IsNullOrEmpty(secret))
        {
            source.ProtectedSecret = _opener.Protect(secret);
            return;
        }

        var after = source.Settings;
        if (!isNew && source.ProtectedSecret is not null && (before.Host != after.Host || before.Port != after.Port || before.Url != after.Url || before.Header != after.Header
            || (before.Encrypt && !after.Encrypt) || (!before.TrustCertificate && after.TrustCertificate)))
        {
            throw new RuleException("Rule.SecretAgain", "Secret");
        }
    }

    private async Task<string> StoreAsync(Stream upload, string? name, CancellationToken cancel)
    {
        if (Path.GetExtension(name)?.ToLowerInvariant() is not (".csv" or ".tsv" or ".txt" or ".xlsx" or ".xlsm" or ".xls") || Path.GetFileName(name)!.Length > 200)
        {
            throw new RuleException("Rule.FileKind", "File");
        }

        var path = _opener.NewFile();
        try
        {
            await WebFile.CopyAsync(upload, path, Limits.Upload, cancel);
            if (ExcelRows.Is(path))
            {
                _ = ExcelRows.Sheets(path);
                return path;
            }

            await using var rows = new CsvRows(path, new ReadSettings { NoHeader = true });
            await using var reader = await rows.OpenAsync(cancel);
            return path;
        }
        catch (Exception ex)
        {
            File.Delete(path);
            throw ex is RuleException rule ? new RuleException(rule.Key, "File", [.. rule.Values]) : ex;
        }
    }

    private void Remove(string stored)
    {
        try
        {
            File.Delete(_opener.FilePath(stored));
        }
        catch (IOException)
        {
            // a run still reads it; the housekeeping takes it later
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9._\-:\\]{1,253}$")]
    private static partial Regex Host();

    [GeneratedRegex("^[A-Za-z0-9-]{1,100}$")]
    private static partial Regex HeaderName();
}
