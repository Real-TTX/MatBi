using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using MatBi.Core;
using MatBi.Core.Data;

namespace MatBi.Infrastructure.Loading;

/// <summary>Loads a web address into a file of its own. Never from link-local addresses, and from this machine itself only when an administrator allows it; also not after a redirect.</summary>
internal static class WebFile
{
    private const int MostRedirects = 5;

    /// <summary>The address is checked where the connection is made, so neither a redirect nor a changed DNS entry gets around it.</summary>
    /// <param name="local">Whether an administrator allows sources on this machine itself. Asked for every connection.</param>
    public static SocketsHttpHandler Handler(Func<bool> local) => new()
    {
        AllowAutoRedirect = false, // done by hand, so that the secret stays with its server
        UseProxy = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        ConnectCallback = async (context, cancel) =>
        {
            var addresses = IPAddress.TryParse(context.DnsEndPoint.Host, out var address) ? [address] : await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancel);
            var allowed = addresses.Where(x => IsAllowed(x) || IPAddress.IsLoopback(x) && local()).ToArray();
            if (allowed.Length == 0)
            {
                throw new RuleException("Load.Address");
            }

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, cancel);
                return new NetworkStream(socket, true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };

    internal static bool IsAllowed(IPAddress address)
    {
        address = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        var bytes = address.GetAddressBytes();
        if (bytes.Length == 16)
        {
            var inner = bytes.AsSpan(0, 12).SequenceEqual((ReadOnlySpan<byte>)[0, 0x64, 0xFF, 0x9B, 0, 0, 0, 0, 0, 0, 0, 0]) || !bytes.AsSpan(0, 12).ContainsAnyExcept((byte)0);
            return !address.IsIPv6LinkLocal && !address.IsIPv6Multicast && !IPAddress.IsLoopback(address) && (!inner || IsAllowed(new IPAddress(bytes.AsSpan(12))));
        }

        return bytes[0] is not (0 or 127 or >= 224) && !(bytes[0] == 169 && bytes[1] == 254);
    }

    public static async Task<string> LoadAsync(HttpClient http, SourceSettings settings, string? secret, CancellationToken cancel)
    {
        if (!Uri.TryCreate(settings.Url, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https"))
        {
            throw new RuleException("Rule.Url", "Url");
        }

        var origin = address;
        for (var i = 0; i <= MostRedirects; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.UserAgent.ParseAdd("MatBi");
            if (!string.IsNullOrEmpty(secret) && !string.IsNullOrEmpty(settings.Header) && Uri.Compare(origin, address, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0)
            {
                request.Headers.TryAddWithoutValidation(settings.Header, secret);
            }

            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
            {
                var next = new Uri(address, location);
                address = next.Scheme == "https" || (next.Scheme == "http" && address.Scheme == "http") ? next : throw new RuleException("Load.Address");
                continue;
            }

            return response.IsSuccessStatusCode ? await SaveAsync(response, cancel) : throw new RuleException("Load.Http", null, (int)response.StatusCode);
        }

        throw new RuleException("Load.Http", null, 310);
    }

    private static async Task<string> SaveAsync(HttpResponseMessage response, CancellationToken cancel)
    {
        var path = Path.GetTempFileName();
        try
        {
            await using var body = await response.Content.ReadAsStreamAsync(cancel);
            await CopyAsync(body, path, Limits.Download, cancel);
            return path;
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    /// <summary>Writes a stream into a file and stops when it is larger than allowed.</summary>
    public static async Task CopyAsync(Stream from, string path, long most, CancellationToken cancel)
    {
        await using var file = File.Create(path);
        var (buffer, total) = (new byte[1 << 16], 0L);
        for (int read; (read = await from.ReadAsync(buffer, cancel)) > 0;)
        {
            if ((total += read) > most)
            {
                throw new RuleException("Load.TooLarge", null, most / 1024 / 1024);
            }

            await file.WriteAsync(buffer.AsMemory(0, read), cancel);
        }
    }
}

/// <summary>JSON from a web address. The file goes when the run is over.</summary>
internal sealed class WebRows(string path, ReadSettings read) : RowSource
{
    private readonly JsonRows _rows = new(path, read);

    public override Task<RowReader> OpenAsync(CancellationToken cancel) => _rows.OpenAsync(cancel);

    public override ValueTask DisposeAsync()
    {
        File.Delete(path);
        return ValueTask.CompletedTask;
    }
}
