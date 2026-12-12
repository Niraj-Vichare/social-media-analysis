namespace Enterprise.CreatorService.Security;

/// <summary>
/// The refresh-token cookie (TARGET_SPEC §2): <c>sma_refresh</c>, HttpOnly, SameSite=Strict, Path=/api/auth,
/// Secure unless the request is plain HTTP in Development/Demo/Testing. Expires with the session's absolute expiry.
/// </summary>
public sealed class RefreshCookie(IHostEnvironment env)
{
    /// <summary>Cookie name.</summary>
    public const string Name = "sma_refresh";

    /// <summary>Cookie path: the browser only sends it to the auth endpoints.</summary>
    public const string Path = "/api/auth";

    private readonly bool _insecureAllowed =
        env.IsDevelopment() || env.IsEnvironment("Demo") || env.IsEnvironment("Testing");

    /// <summary>Reads the raw token from the request, if present.</summary>
    public static string? Read(HttpContext http) =>
        http.Request.Cookies.TryGetValue(Name, out var value) && !string.IsNullOrEmpty(value) ? value : null;

    /// <summary>Sets the cookie with the given value and absolute expiry.</summary>
    public void Write(HttpContext http, string rawToken, DateTime expiresAtUtc) =>
        http.Response.Cookies.Append(Name, rawToken, Options(http, new DateTimeOffset(DateTime.SpecifyKind(expiresAtUtc, DateTimeKind.Utc))));

    /// <summary>Expires the cookie in the browser.</summary>
    public void Clear(HttpContext http) =>
        http.Response.Cookies.Delete(Name, Options(http, DateTimeOffset.UnixEpoch));

    private CookieOptions Options(HttpContext http, DateTimeOffset expires) => new()
    {
        HttpOnly = true,
        Secure = http.Request.IsHttps || !_insecureAllowed,
        SameSite = SameSiteMode.Strict,
        Path = Path,
        Expires = expires,
        IsEssential = true,
    };
}
