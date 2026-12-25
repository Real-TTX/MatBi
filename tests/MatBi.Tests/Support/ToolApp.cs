using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace MatBi.Tests.Support;

/// <summary>The app connected with the agents of a MatAi: the test speaks to its tools as MatAi does, with the client of the official SDK.</summary>
public sealed class ToolApp : TestApp
{
    public const string Key = "mat-tools-0123456789abcdef";

    internal MovedClock Clock { get; } = new();

    protected override IWebHostBuilder Extend(IWebHostBuilder host) => host
        .UseSetting("MAT_PUBLIC_URL", "https://bi.example.com")
        .UseSetting("MAT_AI_TOOLS_URL", "https://ai.example.com")
        .UseSetting("MAT_AI_TOOLS_KEY", Key)
        .ConfigureServices(services => services.AddSingleton<TimeProvider>(Clock));

    /// <param name="subject">The person at MatIdentity, as MatAi says it.</param>
    /// <param name="person">The number of the person in MatAi.</param>
    internal async Task<(bool Ok, string Text)> CallAsync(string tool, object? arguments = null, string? subject = null, string? person = null, string key = Key)
    {
        await using var client = await ClientAsync(subject, person, key);
        var values = System.Text.Json.JsonSerializer.SerializeToElement(arguments ?? new { }).EnumerateObject().ToDictionary(x => x.Name, x => (object?)x.Value);
        var result = await client.CallToolAsync(tool, values);
        return (result.IsError != true, string.Concat(result.Content.OfType<TextContentBlock>().Select(x => x.Text)));
    }

    internal Task<McpClient> ClientAsync(string? subject, string? person, string key)
    {
        var headers = new Dictionary<string, string> { ["Authorization"] = "Bearer " + key };
        if (subject is not null)
        {
            headers["X-Mat-Person-Subject"] = subject;
        }

        if (person is not null)
        {
            headers["X-Mat-Person"] = person;
        }

        var options = new HttpClientTransportOptions { Endpoint = new Uri("http://localhost/mcp"), TransportMode = HttpTransportMode.StreamableHttp, AdditionalHeaders = headers };
        return McpClient.CreateAsync(new HttpClientTransport(options, Browser(), ownsHttpClient: true));
    }
}
