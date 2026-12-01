using PingWatch.Application.Auth;

namespace PingWatch.Api.Auth;

/// <summary>The cookie that keeps someone signed in.</summary>
internal static class RefreshCookie
{
    public const string Name = "pw_refresh";

    public static void Set(HttpResponse response, IssuedRefreshToken token)
    {
        var settings = Settings();
        settings.Expires = token.ExpiresAt;
        response.Cookies.Append(Name, token.Token, settings);
    }

    public static void Clear(HttpResponse response) => response.Cookies.Delete(Name, Settings());

    // SameSite=Strict is the CSRF defence; the web app and API must share a site (e.g. app. and api.).
    private static CookieOptions Settings() => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = "/api/v1/auth",
    };
}