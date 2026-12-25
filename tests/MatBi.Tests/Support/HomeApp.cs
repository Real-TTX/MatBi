using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace MatBi.Tests.Support;

/// <summary>The app connected with the notification centre of a MatOS that lives in the test, without a mail server, and with a clock that can be put forward.</summary>
public sealed class HomeApp : TestApp
{
    internal sealed record Told(string Path, string? Token, JsonElement Body)
    {
        public string? this[string name] => Body.TryGetProperty(name, out var value) ? value.GetString() : null;
    }

    internal ConcurrentQueue<Told> Notices { get; } = new();

    /// <summary>What the centre answers.</summary>
    internal HttpStatusCode Answer { get; set; } = HttpStatusCode.Accepted;

    internal MovedClock Clock { get; } = new();

    protected override IWebHostBuilder Extend(IWebHostBuilder host) => host
        .UseSetting("MAT_PUBLIC_URL", "https://bi.example.com")
        .UseSetting("MATOS_NOTIFY_URL", "http://matos.test:8080/api/notify")
        .UseSetting("MATOS_NOTIFY_TOKEN", "notify-token")
        .ConfigureServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            services.AddHttpClient(Infrastructure.Notices.NoticeWorker.Client).ConfigurePrimaryHttpMessageHandler(() => new Centre(this));
        });

    private sealed class Centre(HomeApp app) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(cancellationToken));
            app.Notices.Enqueue(new Told(request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), body));
            return new HttpResponseMessage(app.Answer) { RequestMessage = request };
        }
    }
}
