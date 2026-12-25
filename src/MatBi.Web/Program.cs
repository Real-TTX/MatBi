using System.Net;
using System.Net.Sockets;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using System.Threading.RateLimiting;
using MatBi.Core;
using MatBi.Core.Configuration;
using MatBi.Core.Rights;
using MatBi.Infrastructure;
using MatBi.Infrastructure.Accounts;
using MatBi.Infrastructure.Data;
using MatBi.Infrastructure.Instance;
using MatBi.Infrastructure.Mail;
using MatBi.Web.Infrastructure;
using MatBi.Web.Platform;
using MatPlatform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.WebEncoders;

if (args is ["--healthcheck"])
{
    return await Health.CheckAsync();
}

TextCatalog.Add(typeof(DependencyInjection).Assembly);
TextCatalog.Add(typeof(Program).Assembly);
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

// The keys that protect the forms and the stored secrets. They lie in the data folder and belong into its backup.
var data = Path.GetFullPath(builder.Configuration["DataDirectory"] ?? "data");
builder.Services.AddDataProtection().PersistKeysToFileSystem(Directory.CreateDirectory(Path.Combine(data, "keys"))).SetApplicationName("MatBi");
builder.Services.Configure<MatBiOptions>(options => options.FilesPath = Path.Combine(data, "files"));

// The platform contract of the Mat apps (copy in MatPlatform/): /api with MAT_API_KEY, the sign-in through MatIdentity, mail through MatSMTP, AI through MatAi.
var publicUrl = MatPlatformSettings.From(builder.Configuration, MatBiPlatform.AppId).AppPublicUrl;
var platform = builder.AddMatPlatform<MatBiPlatform>(o => MatBiPlatform.Describe(o, publicUrl), o =>
{
    o.DefaultLanguage = "de";
    o.DataDirectory = data;
    o.ConnectionsAccess = http => Task.FromResult(http.RequestServices.GetRequiredService<Visitor>().Person?.Can(Right.ManageConnections) is true);
});

// The scheme belongs to the package and is never used to sign anybody in: MatBi has its own session (SessionCookie).
builder.Services.AddAuthentication("matbi.identity").AddCookie("matbi.identity").AddMatIdentitySignIn<MatBiIdentityUsers>(platform, o =>
{
    o.CookieScheme = "matbi.identity";
    o.LoginPath = "/login";
    o.AccessDeniedPath = "/login?local=1&denied=1";
});

var smtp = MatSmtpSettings.From(builder.Configuration);
builder.Services.AddMatBi(
    builder.Configuration.GetConnectionString("Default") ?? throw new InvalidOperationException("The setting ConnectionStrings__Default is missing."),
    new MailSettings(smtp.Host, smtp.Port, smtp.Username, smtp.Password, smtp.FromAddress ?? smtp.Username, smtp.TlsName),
    new InstanceLimits(publicUrl));
builder.Services.AddSingleton<MatBi.Infrastructure.Ai.IAiRelay, MatAiRelay>();
builder.Services.AddSingleton<MatBi.Infrastructure.Notices.INoticeTargets, MatOsNotices>();
builder.Services.AddSingleton<MatBi.Infrastructure.Reports.IReportPainter, MatBi.Web.Documents.ReportPainter>();
builder.Services.AddMatAiTools();
builder.Services.AddSingleton<SessionCookie>();
builder.Services.AddSingleton<PageTexts>();
builder.Services.AddSingleton<Assets>();
builder.Services.AddScoped<Visitor>();
builder.Services.Configure<ForwardedHeadersOptions>(options => TrustedProxies.Configure(options, builder.Configuration[TrustedProxies.Variable]));
builder.Services.Configure<WebEncoderOptions>(options => options.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Name = "matbi.form";
    options.HeaderName = "RequestVerificationToken";
    options.SuppressXFrameOptionsHeader = true; // SecurityHeaders sets it, and leaves it out where a link may stand in a frame
});
builder.Services.Configure<CookieTempDataProviderOptions>(options => options.Cookie.Name = "matbi.note");
builder.Services.AddRazorPages().AddMvcOptions(options =>
{
    options.Filters.Add<AccessFilter>(int.MinValue); // before everything else, also before the check of the form
    options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
});

// Styles and scripts travel compressed. The pages do not: over HTTPS their size would help somebody who guesses at a secret in them.
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.MimeTypes = ["text/css", "text/javascript", "image/svg+xml"];
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(RateLimits.SignIn, RateLimits.PerAddress);
    options.AddPolicy(RateLimits.Tools, RateLimits.OfTools);
});

var app = builder.Build();
UiDates.Zone = TimeZoneInfo.FindSystemTimeZoneById(app.Configuration["TimeZone"] ?? "Europe/Berlin");
await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<DatabaseStarter>().StartAsync();
    try
    {
        if (await scope.ServiceProvider.GetRequiredService<AccountService>().SeedAsync(app.Configuration["MATBI_ADMIN_PASSWORD"]))
        {
            app.Logger.LogInformation("The administrator {Address} is made from MATBI_ADMIN_PASSWORD.", AccountService.SeededAddress);
        }
    }
    catch (RuleException ex)
    {
        app.Logger.LogError("MATBI_ADMIN_PASSWORD makes no administrator: {Reason}", TextCatalog.Get("en", ex.Key, [.. ex.Values]));
    }
}

app.UseForwardedHeaders();
app.UseExceptionHandler("/error");
app.UseStatusCodePagesWithReExecute("/error", "?code={0}");
app.UseMiddleware<SecurityHeaders>();
app.UseResponseCompression();
app.UseStaticFiles(new StaticFileOptions
{
    // a file with its version in the address (?v=) never changes; the others are asked for again
    OnPrepareResponse = file => file.Context.Response.Headers.CacheControl = file.Context.Request.Query.ContainsKey("v") ? "public,max-age=31536000,immutable" : "no-cache",
});
app.UseRouting();
app.UseRateLimiter();
app.UseMiddleware<ToolsGate>();
app.UseMiddleware<SessionMiddleware>();
app.UseMiddleware<LanguageMiddleware>();
app.UseAuthentication();
app.MapMatPlatform();
app.MapMcp(MatAiTools.Path).RequireRateLimiting(RateLimits.Tools);
app.MapRazorPages();
await app.RunAsync();
return 0;

internal static class RateLimits
{
    public const string SignIn = "sign-in";
    public const string Tools = "tools";

    /// <summary>Three hundred calls a minute from one address: MatAi asks for all of its people from there, and nobody guesses a key or a code that way.</summary>
    public static RateLimitPartition<string> OfTools(HttpContext context) =>
        RateLimitPartition.GetFixedWindowLimiter(Source(context.Connection.RemoteIpAddress), _ => new FixedWindowRateLimiterOptions { PermitLimit = 300, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });

    /// <summary>Thirty tries a minute from one address. Opening a page costs nothing.</summary>
    public static RateLimitPartition<string> PerAddress(HttpContext context) => !HttpMethods.IsPost(context.Request.Method)
        ? RateLimitPartition.GetNoLimiter("read")
        : RateLimitPartition.GetFixedWindowLimiter(Source(context.Connection.RemoteIpAddress), _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });

    /// <summary>An IPv6 connection has a whole network of addresses, so its first half counts.</summary>
    internal static string Source(IPAddress? address) => address switch
    {
        null => "unknown",
        { IsIPv4MappedToIPv6: true } => address.MapToIPv4().ToString(),
        { AddressFamily: AddressFamily.InterNetworkV6 } => Convert.ToHexString(address.GetAddressBytes(), 0, 8),
        _ => address.ToString(),
    };
}

/// <summary>Named so that the tests can start the app.</summary>
public partial class Program;
