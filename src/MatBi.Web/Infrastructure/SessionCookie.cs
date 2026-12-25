namespace MatBi.Web.Infrastructure;

/// <summary>
/// Says that somebody has given the password of a link. In a frame on another site the browser only sends it back over HTTPS, and keeps it apart for each of those sites.
/// </summary>
public static class LinkCookie
{
    private static readonly TimeSpan Longest = TimeSpan.FromHours(12);

    public static string? Read(HttpRequest request, string? token)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Cookies[Name(token)];
    }

    public static void Write(HttpResponse response, string token, string proof)
    {
        ArgumentNullException.ThrowIfNull(response);
        var secure = response.HttpContext.Request.IsHttps;
        var options = new CookieOptions { HttpOnly = true, Secure = secure, SameSite = secure ? SameSiteMode.None : SameSiteMode.Lax, Path = "/s", IsEssential = true, MaxAge = Longest };
        if (secure)
        {
            options.Extensions.Add("Partitioned");
        }

        response.Cookies.Append(Name(token), proof, options);
    }

    /// <summary>One for each link, without giving the link away.</summary>
    private static string Name(string? token) => "matbi.link." + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token ?? "")).AsSpan(0, 6));
}

/// <summary>The cookies of the app. <c>Secure</c> follows the request, because MatBi also runs in a home network without HTTPS.</summary>
public sealed class SessionCookie
{
    public const string Name = "matbi";
    private const string LanguageName = "matbi.language";
    private static readonly TimeSpan Longest = TimeSpan.FromDays(400);

    public string? Read(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Cookies[Name];
    }

    public void Write(HttpResponse response, string token, bool persistent)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Cookies.Append(Name, token, Options(response, persistent));
    }

    public void Delete(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Cookies.Delete(Name, Options(response, false));
    }

    public string? ReadLanguage(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Cookies[LanguageName];
    }

    public void WriteLanguage(HttpResponse response, string language)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Cookies.Append(LanguageName, Languages.Read(language), Options(response, true));
    }

    private static CookieOptions Options(HttpResponse response, bool persistent) => new()
    {
        HttpOnly = true,
        Secure = response.HttpContext.Request.IsHttps,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        IsEssential = true,
        MaxAge = persistent ? Longest : null,
    };
}
