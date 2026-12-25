using System.Net;
using System.Text.RegularExpressions;
using MatBi.Core.Accounts;
using MatBi.Core.Rights;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Loading;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MatBi.Tests.Support;

/// <summary>
/// The whole app on a database of its own, per test class. The login of a PostgreSQL administrator comes from <c>MATBI_TEST_DB</c>; without it the tests skip themselves.
/// </summary>
public partial class TestApp : IAsyncLifetime
{
    public const string Password = "Start12345";
    public const string ApiKey = "test-api-key-0123456789";
    private static readonly string? Server = Environment.GetEnvironmentVariable("MATBI_TEST_DB");
    private readonly string _name = "matbi_" + Guid.NewGuid().ToString("N")[..12];
    private readonly string _data = Path.Combine(Path.GetTempPath(), "matbi-tests", Guid.NewGuid().ToString("N"));
    private WebApplicationFactory<Program>? _factory;

    public WebApplicationFactory<Program> Factory => _factory ?? throw new InvalidOperationException("Call Need() first.");

    /// <summary>What the AI answers. No test reaches a real one.</summary>
    internal Func<HttpRequestMessage, string> Ai { get; set; } = _ => "{}";

    /// <summary>The PostgreSQL server of the tests, as a source of its own.</summary>
    internal static NpgsqlConnectionStringBuilder ServerLogin => new(Server);

    internal string DatabaseName => _name;

    /// <summary>What a web address answers. Null: the real way out, with its checks.</summary>
    internal Func<HttpRequestMessage, HttpResponseMessage?>? Web { get; set; }

    /// <summary>What an app for special tests has on top.</summary>
    protected virtual IWebHostBuilder Extend(IWebHostBuilder host) => host;

    /// <summary>Skips the test without a database.</summary>
    public static void Need() => Skip.If(string.IsNullOrEmpty(Server), "MATBI_TEST_DB is not set.");

    public async Task InitializeAsync()
    {
        if (string.IsNullOrEmpty(Server))
        {
            return;
        }

        await RunAsync($"create database {_name}");
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host => Extend(host
            .UseSetting("ConnectionStrings:Default", new NpgsqlConnectionStringBuilder(Server) { Database = _name, MaxPoolSize = 10 }.ConnectionString)
            .UseSetting("MAT_API_KEY", ApiKey)
            .UseSetting("MATAI_URL", "http://matai.test/v1")
            .UseSetting("MATAI_KEY", "relay-key")
            .UseSetting("DataDirectory", _data)
            .ConfigureServices(services => services.AddHttpClient("ai").ConfigurePrimaryHttpMessageHandler(() => new Answers(this)))
            .ConfigureServices(services => services.AddHttpClient(SourceOpener.Client).AddHttpMessageHandler(() => new WebAnswers(this)))));
        _ = _factory.Services;
    }

    public virtual async Task DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
            NpgsqlConnection.ClearAllPools();
            await RunAsync($"drop database {_name} with (force)");
            Directory.Delete(_data, true);
        }
    }

    /// <summary>Runs something with the services of one request.</summary>
    public async Task<T> WithAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }

    public Task WithAsync(Func<IServiceProvider, Task> work) => WithAsync(async sp =>
    {
        await work(sp);
        return 0;
    });

    /// <summary>A person written straight into the database.</summary>
    internal Task<Person> PersonAsync(string name, AppRole role = AppRole.Member) => WithAsync(async sp =>
    {
        var db = sp.GetRequiredService<MatBiDbContext>();
        var account = AccountService.NewAccount(name, name.ToLowerInvariant() + "@example.com", Password, "en", role);
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        return new Person(account.Id, account.Name, account.Email, account.Language, account.Role);
    });

    public HttpClient Browser() => Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>Opens a page and sends its form, as a browser does.</summary>
    internal static async Task<HttpResponseMessage> SendAsync(HttpClient browser, string page, params (string Name, string Value)[] fields)
    {
        var html = await (await browser.GetAsync(new Uri(page, UriKind.Relative))).Content.ReadAsStringAsync();
        var token = Token().Match(html).Groups[1].Value;
        var version = Version().Match(html).Groups[1].Value;
        return await browser.PostAsync(new Uri(page, UriKind.Relative), new FormUrlEncodedContent(
            [.. fields.Select(x => KeyValuePair.Create(x.Name, x.Value)), new("__RequestVerificationToken", token), new("Version", version)]));
    }

    internal async Task<HttpClient> SignInAsync(string email)
    {
        var browser = Browser();
        Assert.Equal(HttpStatusCode.Redirect, (await SendAsync(browser, "/login", ("Email", email), ("Password", Password))).StatusCode);
        return browser;
    }

    private sealed class WebAnswers(TestApp app) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            app.Web?.Invoke(request) is { } answer ? Task.FromResult(answer) : base.SendAsync(request, cancellationToken);
    }

    private sealed class Answers(TestApp app) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(app.Ai(request), System.Text.Encoding.UTF8, "application/json"), RequestMessage = request });
    }

    private static async Task RunAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(Server);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex Token();

    [GeneratedRegex("name=\"Version\" value=\"([^\"]+)\"")]
    private static partial Regex Version();
}
