using Enterprise.CreatorService.Accounts;
using Enterprise.CreatorService.Instagram;
using Enterprise.CreatorService.Security;
using Enterprise.Shared.Web.Api;
using Enterprise.Shared.Web.Auth;

namespace Enterprise.CreatorService.Endpoints;

/// <summary>
/// Bearer-authenticated self-service endpoints: <c>/api/me*</c> and <c>/api/creator/instagram</c>. The tenant comes
/// only from <see cref="ICurrentCreator"/> (JWT <c>sub</c>); no endpoint accepts a creator id from the client.
/// </summary>
public static class MeEndpoints
{
    /// <summary>Maps the endpoints (all require authentication via the fallback policy and explicitly).</summary>
    public static IEndpointRouteBuilder MapMeEndpoints(this IEndpointRouteBuilder app)
    {
        var me = app.MapGroup("/api/me").RequireAuthorization();
        me.MapGet("", GetProfileAsync);
        me.MapPatch("", UpdateProfileAsync);
        me.MapPost("/password", ChangePasswordAsync);
        me.MapGet("/sessions", ListSessionsAsync);
        me.MapDelete("/sessions/{sessionId}", RevokeSessionAsync);

        var instagram = app.MapGroup("/api/creator/instagram").RequireAuthorization();
        instagram.MapPost("", ConnectInstagramAsync);
        instagram.MapDelete("", DisconnectInstagramAsync);
        return app;
    }

    private static async Task<IResult> GetProfileAsync(AccountService accounts, ICurrentCreator current, HttpContext http, CancellationToken ct) =>
        ApiResults.Ok(http, await accounts.GetProfileAsync(current.CreatorId, ct));

    private static async Task<IResult> UpdateProfileAsync(UpdateProfileRequest request, AccountService accounts, ICurrentCreator current,
        HttpContext http, CancellationToken ct) =>
        ApiResults.Ok(http, await accounts.UpdateProfileAsync(current.CreatorId, request, ct));

    private static async Task<IResult> ChangePasswordAsync(ChangePasswordRequest request, AccountService accounts, ICurrentCreator current,
        CancellationToken ct)
    {
        await accounts.ChangePasswordAsync(current.CreatorId, CurrentSession(current), request, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ListSessionsAsync(AccountService accounts, ICurrentCreator current, HttpContext http, CancellationToken ct) =>
        ApiResults.Ok(http, await accounts.ListSessionsAsync(current.CreatorId, CurrentSession(current), ct));

    private static async Task<IResult> RevokeSessionAsync(string sessionId, AccountService accounts, ICurrentCreator current,
        RefreshCookie cookie, HttpContext http, CancellationToken ct)
    {
        // Malformed ids are indistinguishable from someone else's: 404, not 400.
        if (!Guid.TryParse(sessionId, out var id))
            throw new ResourceNotFoundException("Session not found.");

        await accounts.RevokeSessionAsync(current.CreatorId, id, ct);
        if (id == CurrentSession(current))
            cookie.Clear(http);
        return Results.NoContent();
    }

    private static async Task<IResult> ConnectInstagramAsync(ConnectInstagramRequest request, InstagramConnectionService instagram,
        ICurrentCreator current, HttpContext http, CancellationToken ct)
    {
        var command = new InstagramConnectCommand(request.InstagramUserId, request.Username, request.AccessToken, request.ExpiresAt);
        return ApiResults.Ok(http, await instagram.ConnectAsync(current.CreatorId, command, ct), message: "Instagram account connected.");
    }

    private static async Task<IResult> DisconnectInstagramAsync(InstagramConnectionService instagram, ICurrentCreator current, CancellationToken ct)
    {
        await instagram.DisconnectAsync(current.CreatorId, ct);
        return Results.NoContent();
    }

    private static Guid? CurrentSession(ICurrentCreator current) =>
        Guid.TryParse(current.SessionId, out var sid) ? sid : null;
}
