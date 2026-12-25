using System.Globalization;
using MatBi.Core.Data;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Sources;
using MatBi.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatBi.Web.Pages.Workspace.Sources;

/// <summary>Makes a source (<c>/sources/new</c>) or changes one, and tries it.</summary>
[NeedsLevel(WorkspaceLevel.Edit)]
[RequestSizeLimit(Limits.Upload + (1 << 20))]
[RequestFormLimits(MultipartBodyLengthLimit = Limits.Upload + (1 << 20))]
public sealed class EditModel(DataSourceService sources) : WorkspacePage
{
    [BindProperty(SupportsGet = true)]
    public string Source { get; set; } = "";

    [BindProperty]
    public SourceKind Kind { get; set; } = SourceKind.Postgres;

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public IFormFile? Upload { get; set; }

    [BindProperty]
    public string? Host { get; set; }

    [BindProperty]
    public int? Port { get; set; }

    [BindProperty]
    public string? Database { get; set; }

    [BindProperty(Name = "User")]
    public string? Login { get; set; }

    [BindProperty(Name = "Url")]
    public string? Address { get; set; }

    [BindProperty]
    public string? Header { get; set; }

    [BindProperty]
    public string? Secret { get; set; }

    /// <summary>What was typed before the page came back. Only the services can read it.</summary>
    [BindProperty]
    public string? SealedSecret { get; set; }

    [BindProperty]
    public bool Encrypt { get; set; } = true;

    [BindProperty]
    public bool TrustCertificate { get; set; }

    [BindProperty]
    public uint Version { get; set; }

    public bool Fresh => Source == "new";

    public string Title { get; private set; } = "";

    public string? FileName { get; private set; }

    /// <summary>Whose MatDrive the file is in.</summary>
    public string? Account { get; private set; }

    /// <summary>All files in it are read.</summary>
    public bool IsFolder { get; private set; }

    public bool HasSecret { get; private set; }

    public bool Works { get; private set; }

    public IReadOnlyList<Choice> Kinds { get; } = [.. Enum.GetValues<SourceKind>().Where(x => x is not (SourceKind.App or SourceKind.Drive)).Select(x => new Choice(x.ToString(), T("SourceKind." + x)))];

    private long Id => long.TryParse(Source, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    public Task OnGetAsync() => LoadAsync(true);

    public async Task<IActionResult> OnPostAsync()
    {
        await using var file = Upload?.OpenReadStream();
        var saved = 0L;
        if (await TryAsync(async () => saved = await sources.SaveAsync(Person, Workspace.Id, Known(), Form(file), Ct)))
        {
            Flash(T("Page.Saved"));
            return Redirect(Fresh ? Here("/imports/new/edit?from=" + saved) : Here("/sources"));
        }

        KeepSecret();
        await LoadAsync(Conflicted);
        return Page();
    }

    public async Task<IActionResult> OnPostTestAsync()
    {
        Works = await TryAsync(() => sources.TestAsync(Person, Workspace.Id, Known(), Form(null), Ct));
        KeepSecret();
        await LoadAsync(false);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        ModelState.Clear();
        if (await TryAsync(() => sources.DeleteAsync(Person, Workspace.Id, Known(), Ct)))
        {
            Flash(T("Page.Deleted"));
            return Redirect(Here("/sources"));
        }

        await LoadAsync(true);
        return Page();
    }

    private void KeepSecret()
    {
        SealedSecret = Conflicted ? null : sources.Seal(Form(null));
        ModelState.Remove(nameof(SealedSecret));
    }

    private long Known() => Fresh || Id > 0 ? Id : throw new NotFoundException();

    private SourceForm Form(Stream? file) => new(Name, Kind,
        new SourceSettings { Host = Host, Port = Port, Database = Database, User = Login, Encrypt = Encrypt, TrustCertificate = TrustCertificate, Url = Address, Header = Header }, Secret, Version, Upload?.FileName, file, SealedSecret);

    private async Task LoadAsync(bool values)
    {
        if (Fresh)
        {
            return;
        }

        var source = await sources.OpenAsync(Person, Workspace.Id, Known(), Ct);
        (Title, Kind, FileName, HasSecret, Account, IsFolder) = (source.Name, source.Kind, source.Settings.FileName, source.HasSecret, source.Settings.Account, source.Settings.DriveFolder);
        if (values)
        {
            var settings = source.Settings;
            (Name, Host, Port, Database, Login, Address, Header, Encrypt, TrustCertificate, Version) =
                (source.Name, settings.Host, settings.Port, settings.Database, settings.User, settings.Url, settings.Header, settings.Encrypt, settings.TrustCertificate, source.Version);
        }
    }
}
