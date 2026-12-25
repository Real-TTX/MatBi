using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Accounts;
using MatBi.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace MatBi.Infrastructure.Loading;

/// <summary>A MatDrive and the account in it. The password goes to this address and nowhere else.</summary>
internal sealed record DrivePlace(string Address, string? Email = null, string? Password = null);

internal sealed record DriveCrumb(long Id, string Name);

/// <param name="Location">The path of the folder it lies in.</param>
internal sealed record DriveItem(long Id, string Kind, string Name, long Size, string? ETag, DateTimeOffset ModifiedAt, string? Location, bool IsTrashed, IReadOnlyList<DriveCrumb>? Ancestors)
{
    public bool IsFolder => Kind == "Folder";

    public string Path => $"{Location?.TrimEnd('/')}/{Name}";

    /// <summary>Something MatBi can make a table of.</summary>
    public bool IsData => !IsFolder && System.IO.Path.GetExtension(Name).ToLowerInvariant() is ".csv" or ".tsv" or ".txt" or ".xlsx" or ".xlsm" or ".xls";
}

/// <param name="Folder">Null: the drive itself.</param>
internal sealed record DriveListing(DriveItem? Folder, IReadOnlyList<DriveCrumb>? Ancestors, IReadOnlyList<DriveItem>? Items, int Total);

internal sealed record DriveStart(string DeviceCode, string UserCode, string VerificationUrl, int Interval, int ExpiresIn);

/// <param name="AppPassword">Comes once.</param>
internal sealed record DriveGrant(string? Status, string? Email, string? Name, string? AppPassword);

/// <summary>Speaks with a MatDrive the way its own apps do (<c>/api/v1/drive</c>): sign-in with an approval over there, files, folders. Every address goes through the same check as a web source.</summary>
internal sealed class DriveClient(MatBiDbContext db, IDataProtectionProvider protection, IHttpClientFactory http)
{
    public const string Name = "MatDrive";

    /// <summary>How MatDrive knows this app: in the approval, at the app password and at each version of a file.</summary>
    private const string App = "matbi";

    /// <summary>The most entries MatDrive names at once.</summary>
    public const int Page = 500;

    /// <summary>The largest file MatDrive takes in one piece.</summary>
    private const long MostUpload = 64L * 1024 * 1024;
    private const string Root = "/api/v1/drive";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IDataProtector _secrets = protection.CreateProtector("MatBi.DriveLink");

    private sealed record Info(string? Product, bool DeviceSignIn);

    public string Protect(string password) => _secrets.Protect(password);

    /// <summary>The MatDrive of a connection, as long as the account it belongs to may still sign in here.</summary>
    /// <exception cref="RuleException">It is not there any more.</exception>
    public async Task<DrivePlace> PlaceAsync(long? link, CancellationToken cancel)
    {
        var one = link is null ? null : await db.DriveLinks.AsNoTracking().SingleOrDefaultAsync(x => x.Id == link && !x.Account!.Disabled, cancel);
        try
        {
            return one is null ? throw new RuleException("Load.Drive.NoLink") : new DrivePlace(one.Address, one.Email, _secrets.Unprotect(one.ProtectedSecret));
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            throw new RuleException("Load.SecretLost");
        }
    }

    /// <exception cref="RuleException">There is no MatDrive at this address, or one that is too old for the sign-in.</exception>
    public async Task CheckAsync(DrivePlace place, CancellationToken cancel)
    {
        try
        {
            if (await GetAsync<Info>(place, "/info", cancel) is { Product: Name, DeviceSignIn: true })
            {
                return;
            }
        }
        catch (RuleException ex) when (ex.Key is "Load.App.NoAnswer" or "Load.Http" or "Load.Drive.Withdrawn" or "Load.Drive.Gone")
        {
            // something else lives there
        }

        throw new RuleException("Load.Drive.None", "Url");
    }

    public async Task<DriveStart> StartAsync(DrivePlace place, string device, CancellationToken cancel)
    {
        using var response = await SendAsync(place, HttpMethod.Post, "/device/start", Body(new { app = App, deviceName = device }), cancel);
        var start = response.StatusCode == HttpStatusCode.OK ? await ReadAsync<DriveStart>(response, cancel) : throw Fail(response.StatusCode);
        return start is { DeviceCode.Length: > 0 and <= 400, UserCode.Length: > 0 and <= 20 } && Uri.TryCreate(start.VerificationUrl, UriKind.Absolute, out var url) && url.Scheme is "http" or "https"
            ? start with { Interval = Math.Clamp(start.Interval, 3, 30), ExpiresIn = Math.Clamp(start.ExpiresIn, 30, 3600) } : throw NoAnswer();
    }

    public async Task<(ApprovalState State, DriveGrant? Grant)> PollAsync(DrivePlace place, string code, CancellationToken cancel)
    {
        using var response = await SendAsync(place, HttpMethod.Post, "/device/poll", Body(new { deviceCode = code }), cancel);
        switch ((int)response.StatusCode)
        {
            case 200:
                var grant = await ReadAsync<DriveGrant>(response, cancel);
                return grant is { AppPassword: { Length: > 0 and <= 500 }, Email: { Length: > 0 and <= Limits.Email } } ? (ApprovalState.Granted, grant) : throw NoAnswer();
            case 202 or 429:
                return (ApprovalState.Waiting, null);
            case 403:
                return (ApprovalState.Denied, null);
            case 410 or 400:
                return (ApprovalState.Gone, null);
            default:
                throw Fail(response.StatusCode);
        }
    }

    /// <summary>What lies in a folder, the folders first.</summary>
    /// <param name="folder">Null: the drive itself.</param>
    public Task<DriveListing> ListAsync(DrivePlace place, long? folder, int offset, CancellationToken cancel) =>
        GetAsync<DriveListing>(place, FormattableString.Invariant($"/items?sort=Name&offset={offset}&limit={Page}{(folder is null ? "" : $"&parentId={folder}")}"), cancel);

    /// <exception cref="RuleException">It is gone, or it lies in the trash.</exception>
    public async Task<DriveItem> ItemAsync(DrivePlace place, long id, CancellationToken cancel) =>
        await GetAsync<DriveItem>(place, FormattableString.Invariant($"/items/{id}"), cancel) is { IsTrashed: false } item ? item : throw new RuleException("Load.Drive.Gone");

    /// <summary>Writes the content of a file to the disk.</summary>
    public async Task DownloadAsync(DrivePlace place, long id, string path, long most, CancellationToken cancel)
    {
        using var response = await SendAsync(place, HttpMethod.Get, FormattableString.Invariant($"/items/{id}/content"), null, cancel);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw Fail(response.StatusCode);
        }

        await using var body = await response.Content.ReadAsStreamAsync(cancel);
        await WebFile.CopyAsync(body, path, most, cancel);
    }

    /// <summary>Puts a new file into a folder. When the name is taken MatDrive finds a free one.</summary>
    /// <returns>The file as it lies there.</returns>
    public async Task<DriveItem> UploadAsync(DrivePlace place, long? folder, string name, byte[] bytes, CancellationToken cancel)
    {
        if (bytes.Length > MostUpload)
        {
            throw new RuleException("Load.TooLarge", null, MostUpload / 1024 / 1024);
        }

        using var response = await SendAsync(place, HttpMethod.Post, FormattableString.Invariant($"/files?name={Uri.EscapeDataString(name)}&onConflict=Rename{(folder is null ? "" : $"&parentId={folder}")}"), new ByteArrayContent(bytes), cancel);
        return response.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK ? await ReadAsync<DriveItem>(response, cancel) : throw Fail(response.StatusCode);
    }

    private async Task<T> GetAsync<T>(DrivePlace place, string path, CancellationToken cancel)
    {
        using var response = await SendAsync(place, HttpMethod.Get, path, null, cancel);
        return response.StatusCode == HttpStatusCode.OK ? await ReadAsync<T>(response, cancel) : throw Fail(response.StatusCode);
    }

    private async Task<HttpResponseMessage> SendAsync(DrivePlace place, HttpMethod method, string path, HttpContent? body, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(method, place.Address + Root + path) { Content = body };
        request.Headers.UserAgent.ParseAdd("MatBi");
        request.Headers.Add("X-App", App);
        request.Headers.Add("X-Device-Name", "MatBi");
        if (place.Password is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{place.Email}:{place.Password}")));
        }

        using var client = http.CreateClient(SourceOpener.Client);
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
    }

    private static StringContent Body(object body) => new(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancel)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(await MatAppClient.BodyAsync(response, cancel), Json) ?? throw NoAnswer();
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw NoAnswer();
        }
    }

    private static RuleException Fail(HttpStatusCode status) => (int)status switch
    {
        401 => new RuleException("Load.Drive.Withdrawn"),
        404 => new RuleException("Load.Drive.Gone"),
        413 => new RuleException("Load.TooLarge", null, MostUpload / 1024 / 1024),
        429 or 503 => new RuleException("Load.App.Busy", null, Name),
        507 => new RuleException("Load.Drive.Full"),
        _ => new RuleException("Load.Http", null, (int)status),
    };

    private static RuleException NoAnswer() => new("Load.App.NoAnswer", null, Name);
}
