using System.Globalization;
using MatBi.Infrastructure.Accounts;

namespace MatBi.Web.Infrastructure;

/// <summary>Headers of every answer. Scripts and styles only from our own files.</summary>
public sealed class SecurityHeaders(RequestDelegate next, MatPlatform.MatPlatformSettings platform)
{
    // the sign-out leads on to MatIdentity, and browsers check that as the target of the form
    private readonly string _policy = Policy + (Uri.TryCreate(platform.Authority, UriKind.Absolute, out var identity) ? " " + identity.GetLeftPart(UriPartial.Authority) : "");

    private const string NoFrame = "frame-ancestors 'none'";
    private const string Policy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; frame-src 'none'; object-src 'none'; " +
        "base-uri 'self'; " + NoFrame + "; form-action 'self'";

    /// <summary>
    /// For a dashboard behind a link: no search engine, and nobody it leads to learns the address. It may stand in a frame of the sites that were entered for the link, everywhere else framing
    /// stays forbidden.
    /// </summary>
    /// <param name="sites">Origins the service has checked. Nothing else may come into the header.</param>
    public static void ForLink(IHeaderDictionary headers, IReadOnlyList<string> sites)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(sites);
        headers["Referrer-Policy"] = "no-referrer";
        headers["X-Robots-Tag"] = "noindex, nofollow, noarchive";
        if (sites.Count > 0)
        {
            headers.ContentSecurityPolicy = headers.ContentSecurityPolicy.ToString().Replace(NoFrame, "frame-ancestors " + string.Join(' ', sites), StringComparison.Ordinal);
            headers.Remove("X-Frame-Options"); // it cannot name a site
        }
    }

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = _policy;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "same-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        return next(context);
    }
}

/// <summary>Reads the session cookie, once per request.</summary>
public sealed class SessionMiddleware(RequestDelegate next, SessionCookie cookie)
{
    public async Task InvokeAsync(HttpContext context, Visitor visitor, SessionService sessions)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(visitor);
        ArgumentNullException.ThrowIfNull(sessions);
        var nobody = context.Request.Path.StartsWithSegments("/error") || context.Request.Path.StartsWithSegments("/s") || context.Request.Path == Health.Path;
        if (visitor.Session is null && !nobody && cookie.Read(context.Request) is { } token)
        {
            visitor.Session = await sessions.FindAsync(token, context.RequestAborted);
            if (visitor.Session is null)
            {
                cookie.Delete(context.Response);
            }
        }

        // what somebody signed in has seen must not come back out of a cache, not even with the back button after signing out
        context.Response.Headers.CacheControl = "no-cache, no-store";
        await next(context);
    }
}

/// <summary>The language: of the account, else of the cookie, else of the browser.</summary>
public sealed class LanguageMiddleware(RequestDelegate next, SessionCookie cookie)
{
    public Task InvokeAsync(HttpContext context, Visitor visitor)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(visitor);
        var language = visitor.Person?.Language ?? cookie.ReadLanguage(context.Request) ?? OfBrowser(context.Request);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(Languages.Read(language));
        return next(context);
    }

    private static string? OfBrowser(HttpRequest request) => request.GetTypedHeaders().AcceptLanguage
        .OrderByDescending(x => x.Quality ?? 1).Select(x => x.Value.ToString().Split('-')[0])
        .FirstOrDefault(code => Languages.All.Contains(code, StringComparer.OrdinalIgnoreCase));
}

/// <summary>Whether the app works, for Docker. The platform package answers the address.</summary>
public static class Health
{
    public const string Path = "/api/health";

    /// <summary>The check inside of the container (<c>--healthcheck</c>): the image has no curl.</summary>
    public static async Task<int> CheckAsync()
    {
        var port = (Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS") ?? "2442").Split(';')[0];
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            using var answer = await client.GetAsync(new Uri($"http://127.0.0.1:{port}{Path}"));
            return answer.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return 1;
        }
    }
}
