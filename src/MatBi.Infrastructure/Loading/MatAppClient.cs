using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MatBi.Core;
using MatBi.Core.Data;

namespace MatBi.Infrastructure.Loading;

/// <summary>Where another Mat app is and what opens it.</summary>
/// <param name="Name">For the messages.</param>
/// <param name="Token">Goes to this address and nowhere else. No redirect is followed.</param>
internal sealed record AppPlace(string Address, string Name, string? Token, string Language);

/// <summary>How an approval stands. A token comes once.</summary>
internal enum ApprovalState
{
    Waiting,
    Granted,
    Denied,
    Gone,
}

/// <summary>Speaks the contract <c>data.tables</c> (docs/DATA-CONTRACT.md) with another Mat app, through the same door as every web address: the address is checked where the connection is made.</summary>
internal sealed class MatAppClient(IHttpClientFactory http)
{
    private const int MostTries = 6;
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(60);

    /// <summary>The address as it is stored. Without a scheme it is https.</summary>
    public static string Address(string? address)
    {
        address = address?.Trim().TrimEnd('/') ?? "";
        address = address.Length > 0 && !address.Contains("://", StringComparison.Ordinal) ? "https://" + address : address;
        return address.Length <= 300 && Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri is { UserInfo.Length: 0, Query.Length: 0, Fragment.Length: 0 }
            ? address : throw new RuleException("Rule.Url", "Url");
    }

    /// <summary>What app it is, once it is clear that both speak the same version.</summary>
    public async Task<AppName> InfoAsync(AppPlace place, CancellationToken cancel)
    {
        AppInfo? info;
        try
        {
            info = await GetAsync<AppInfo>(place, "/info", cancel);
        }
        catch (RuleException ex) when (ex.Key is "Load.App.NoAnswer" or "Load.App.Withdrawn" or "Load.App.Unknown" or "Load.Http")
        {
            throw new RuleException("Load.App.None", "Url");
        }

        if (info.Contract != AppContract.Capability || info.App is not { Id: { Length: > 0 and <= 60 } id, Name: { Length: > 0 and <= Limits.Name - 10 } name } || info.Versions is not { Count: > 0 } versions)
        {
            throw new RuleException("Load.App.None", "Url");
        }

        return versions.Contains(AppContract.Version) ? new AppName(id, name, info.App.Version) : throw Old(name, versions);
    }

    public async Task<AppSignIn> StartAsync(AppPlace place, string device, CancellationToken cancel)
    {
        var answer = await PostAsync(place, "/device/start", new { client = AppContract.Client, deviceName = device }, cancel);
        var start = answer.Status == HttpStatusCode.OK ? Read<AppSignIn>(place, answer.Body) : throw Fail(place, answer.Status);
        return start is { DeviceCode.Length: > 0 and <= 400, UserCode.Length: > 0 and <= 20 } && Uri.TryCreate(start.VerificationUrl, UriKind.Absolute, out var url) && url.Scheme is "http" or "https"
            ? start with { Interval = Math.Clamp(start.Interval, 2, 30), ExpiresIn = Math.Clamp(start.ExpiresIn, 30, 3600) } : throw NoAnswer(place);
    }

    public async Task<(ApprovalState State, AppToken? Token)> PollAsync(AppPlace place, string code, CancellationToken cancel)
    {
        var answer = await PostAsync(place, "/device/poll", new { deviceCode = code }, cancel);
        switch ((int)answer.Status)
        {
            case 200:
                var token = Read<AppToken>(place, answer.Body);
                return token.Token is { Length: > 0 and <= 4000 } ? (ApprovalState.Granted, token) : throw NoAnswer(place);
            case 428 or 429:
                return (ApprovalState.Waiting, null);
            case 400:
                return (answer.Body.Contains("access_denied", StringComparison.Ordinal) ? ApprovalState.Denied : ApprovalState.Gone, null);
            default:
                throw Fail(place, answer.Status);
        }
    }

    public async Task<AppSchema> SchemaAsync(AppPlace place, CancellationToken cancel) => (await GetAsync<AppSchema>(place, "/v1/schema", cancel)).Check();

    public Task<AppRowsPage> RowsAsync(AppPlace place, string table, string? since, string? cursor, int take, CancellationToken cancel) => GetAsync<AppRowsPage>(place, FormattableString.Invariant(
        $"/v1/tables/{Uri.EscapeDataString(table)}/rows?take={take}{(since is null ? "" : "&since=" + Uri.EscapeDataString(since))}{(cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor))}"), cancel);

    /// <summary>Gives the approval back. Whether that worked does not matter: the token is thrown away either way.</summary>
    public async Task LeaveAsync(AppPlace place, CancellationToken cancel)
    {
        try
        {
            using var request = Request(place, HttpMethod.Delete, "/v1/access");
            using var client = http.CreateClient(SourceOpener.Client);
            using var response = await client.SendAsync(request, cancel);
        }
        catch (Exception ex) when (ex is HttpRequestException or RuleException or IOException or OperationCanceledException && !cancel.IsCancellationRequested)
        {
            // it is not there any more
        }
    }

    /// <summary>Asks, and waits when the app says that it is being asked too much.</summary>
    private async Task<T> GetAsync<T>(AppPlace place, string path, CancellationToken cancel)
    {
        for (var i = 1; ; i++)
        {
            using var request = Request(place, HttpMethod.Get, path);
            using var client = http.CreateClient(SourceOpener.Client);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable && i < MostTries)
            {
                var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1 << i);
                await Task.Delay(wait < LongestWait ? wait : LongestWait, cancel);
                continue;
            }

            return response.StatusCode == HttpStatusCode.OK ? Read<T>(place, await BodyAsync(response, cancel)) : throw Fail(place, response.StatusCode);
        }
    }

    private async Task<(HttpStatusCode Status, string Body)> PostAsync(AppPlace place, string path, object body, CancellationToken cancel)
    {
        using var request = Request(place, HttpMethod.Post, path);
        request.Content = new StringContent(JsonSerializer.Serialize(body, AppContract.Json), Encoding.UTF8, "application/json");
        using var client = http.CreateClient(SourceOpener.Client);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        return (response.StatusCode, await BodyAsync(response, cancel));
    }

    private static HttpRequestMessage Request(AppPlace place, HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, place.Address + AppContract.Root + path);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue(place.Language));
        request.Headers.UserAgent.ParseAdd("MatBi");
        if (place.Token is { } token)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    internal static async Task<string> BodyAsync(HttpResponseMessage response, CancellationToken cancel)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancel);
        using var body = new MemoryStream();
        var buffer = new byte[1 << 16];
        for (int read; (read = await stream.ReadAsync(buffer, cancel)) > 0;)
        {
            if (body.Length + read > Limits.AppPage)
            {
                throw new RuleException("Load.TooLarge", null, Limits.AppPage / 1024 / 1024);
            }

            body.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(body.GetBuffer(), 0, (int)body.Length);
    }

    private static T Read<T>(AppPlace place, string body)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(body, AppContract.Json) ?? throw NoAnswer(place);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw NoAnswer(place);
        }
    }

    private static RuleException Fail(AppPlace place, HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => new RuleException("Load.App.Withdrawn", null, place.Name),
        HttpStatusCode.Forbidden => new RuleException("Load.App.Forbidden", null, place.Name),
        HttpStatusCode.NotFound => new RuleException("Load.App.Unknown", null, place.Name),
        HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable => new RuleException("Load.App.Busy", null, place.Name),
        _ => new RuleException("Load.Http", null, (int)status),
    };

    private static RuleException NoAnswer(AppPlace place) => new("Load.App.NoAnswer", null, place.Name);

    internal static RuleException Old(string name, IReadOnlyList<int> versions) => new("Load.App.Version", null, name, string.Join(", ", versions.Take(5)), AppContract.Version);
}
