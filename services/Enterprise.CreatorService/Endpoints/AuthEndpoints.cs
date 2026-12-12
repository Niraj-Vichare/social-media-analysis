using Enterprise.CreatorService.Accounts;
using Enterprise.CreatorService.Security;
using Enterprise.CreatorService.Sessions;
using Enterprise.Shared.Web.Api;
using Enterprise.Shared.Web.Auth;

namespace Enterprise.CreatorService.Endpoints;

/// <summary>Envelope helpers for minimal-API handlers.</summary>
internal static class ApiResults
{
    /// <summary>Success envelope.</summary>
    public static IResult Ok<T>(HttpContext http, T data, int status = StatusCodes.Status200OK, string message = "Success") =>
        Results.Json(ApiResponse<T>.Ok(data, message, status, http.TraceIdentifier), statusCode: status);

    /// <summary>Error envelope with a fixed, client-safe message.</summary>
    public static IResult Fail(HttpContext http, string message, int status) =>
        Results.Json(ApiResponse<object>.Fail(message, status, http.TraceIdentifier), statusCode: status);
}

/// <summary><c>/api/auth/*</c> (TARGET_SPEC §3).</summary>
public static class AuthEndpoints
{
    /// <summary>Rate-limiter policy name for login/register/refresh.</summary>
    public const string RateLimitPolicy = "auth-per-ip";

    private const string SessionInvalidMessage = "Session expired or invalid.";

    /// <summary>Maps the auth endpoints.</summary>
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth");

        group.MapPost("/register", RegisterAsync).AllowAnonymous().RequireRateLimiting(RateLimitPolicy);
        group.MapPost("/login", LoginAsync).AllowAnonymous().RequireRateLimiting(RateLimitPolicy);
        group.MapPost("/refresh", RefreshAsync).AllowAnonymous().RequireRateLimiting(RateLimitPolicy)
            .AddEndpointFilter<CsrfHeaderFilter>();
        group.MapPost("/logout", LogoutAsync).AllowAnonymous().AddEndpointFilter<CsrfHeaderFilter>();
        group.MapPost("/logout-all", LogoutAllAsync).RequireAuthorization().AddEndpointFilter<CsrfHeaderFilter>();
        return app;
    }

    private static async Task<IResult> RegisterAsync(RegisterRequest request, AuthService auth, HttpContext http, CancellationToken ct)
    {
        var creator = await auth.RegisterAsync(request, ct);
        return ApiResults.Ok(http, new RegisterResponse(creator), StatusCodes.Status201Created, "Registered.");
    }

    private static async Task<IResult> LoginAsync(LoginRequest request, AuthService auth, RefreshCookie cookie, HttpContext http, CancellationToken ct)
    {
        var outcome = await auth.LoginAsync(request, ClientInfo.From(http), ct);
        if (outcome is null)
            return ApiResults.Fail(http, AuthService.GenericLoginFailure, StatusCodes.Status401Unauthorized);

        cookie.Write(http, outcome.Session.RefreshToken, outcome.Session.ExpiresAt);
        return ApiResults.Ok(http, new AuthResponse(outcome.Access.Token, outcome.Access.ExpiresIn, outcome.Creator));
    }

    private static async Task<IResult> RefreshAsync(AuthService auth, RefreshCookie cookie, HttpContext http, CancellationToken ct)
    {
        var (_, outcome) = await auth.RefreshAsync(RefreshCookie.Read(http), ClientInfo.From(http), ct);
        if (outcome is null)
        {
            cookie.Clear(http);
            return ApiResults.Fail(http, SessionInvalidMessage, StatusCodes.Status401Unauthorized);
        }

        cookie.Write(http, outcome.Session.RefreshToken, outcome.Session.ExpiresAt);
        return ApiResults.Ok(http, new AuthResponse(outcome.Access.Token, outcome.Access.ExpiresIn, outcome.Creator));
    }

    private static async Task<IResult> LogoutAsync(AuthService auth, RefreshCookie cookie, HttpContext http, CancellationToken ct)
    {
        await auth.LogoutAsync(RefreshCookie.Read(http), ct);
        cookie.Clear(http);
        return Results.NoContent();
    }

    private static async Task<IResult> LogoutAllAsync(AuthService auth, ICurrentCreator current, RefreshCookie cookie, HttpContext http, CancellationToken ct)
    {
        await auth.LogoutAllAsync(current.CreatorId, ct);
        cookie.Clear(http);
        return Results.NoContent();
    }
}
