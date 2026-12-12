namespace Enterprise.CreatorService.Accounts;

// REST contracts (TARGET_SPEC §3). JSON is camelCase via the default web serializer options.
// Request properties are nullable so that missing fields produce field-level 400s instead of binder errors.

/// <summary>POST /api/auth/register body.</summary>
public sealed record RegisterRequest(string? Email, string? Password, string? DisplayName);

/// <summary>POST /api/auth/login body.</summary>
public sealed record LoginRequest(string? Email, string? Password);

/// <summary>PATCH /api/me body.</summary>
public sealed record UpdateProfileRequest(string? DisplayName);

/// <summary>POST /api/me/password body.</summary>
public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

/// <summary>POST /api/creator/instagram body (manual/demo connect; real Meta OAuth is out of scope).</summary>
public sealed record ConnectInstagramRequest(string? InstagramUserId, string? Username, string? AccessToken, DateTimeOffset? ExpiresAt);

/// <summary>Instagram connection state as shown to the owner. The token itself is never returned.</summary>
/// <param name="Connected">Whether an Instagram account is connected.</param>
/// <param name="Username">Instagram handle.</param>
/// <param name="TokenStatus"><c>valid|expired|revoked|refresh_failed</c>, or null when not connected.</param>
public sealed record InstagramStatusDto(bool Connected, string? Username, string? TokenStatus);

/// <summary>Creator profile (GET /api/me, and the <c>creator</c> member of auth responses).</summary>
public sealed record CreatorProfileDto(int CreatorId, string Email, string DisplayName, DateTimeOffset CreatedAt, InstagramStatusDto Instagram);

/// <summary>Login/refresh response data. The refresh token travels only in the cookie.</summary>
public sealed record AuthResponse(string AccessToken, int ExpiresIn, CreatorProfileDto Creator);

/// <summary>Register response data.</summary>
public sealed record RegisterResponse(CreatorProfileDto Creator);

/// <summary>One active session of the caller.</summary>
public sealed record SessionDto(Guid SessionId, DateTimeOffset CreatedAt, DateTimeOffset LastUsedAt, string? UserAgent, bool Current);

/// <summary>Stored values of <c>creators.instagram_tokens.status</c>.</summary>
public static class InstagramTokenStatus
{
    /// <summary>Usable.</summary>
    public const string Valid = "valid";
    /// <summary>Past expiry (Instagram cannot refresh expired tokens).</summary>
    public const string Expired = "expired";
    /// <summary>Revoked.</summary>
    public const string Revoked = "revoked";
    /// <summary>Instagram rejected the token during refresh; the creator must reconnect.</summary>
    public const string RefreshFailed = "refresh_failed";
}
