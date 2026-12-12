namespace Enterprise.CreatorService.Data;

/// <summary>
/// Row of <c>creators.accounts</c> joined with the creator's Instagram token state (if any).
/// Timestamps are UTC <see cref="DateTime"/> (Npgsql maps <c>timestamptz</c> to <c>DateTimeKind.Utc</c>).
/// </summary>
public sealed class CreatorAccount
{
    /// <summary>Tenant id (identity, starts at 1001). Emitted as the JWT <c>sub</c>.</summary>
    public int CreatorId { get; init; }
    /// <summary>Login e-mail (citext, unique, case-insensitive).</summary>
    public string Email { get; init; } = string.Empty;
    /// <summary>ASP.NET Identity v3 PBKDF2 hash. Never leaves the service.</summary>
    public string PasswordHash { get; init; } = string.Empty;
    /// <summary>Display name (1..100 chars).</summary>
    public string DisplayName { get; init; } = string.Empty;
    /// <summary>Inactive accounts cannot log in, refresh, or be validated over gRPC.</summary>
    public bool IsActive { get; init; }
    /// <summary>Consecutive failed logins since the last success or lock.</summary>
    public int FailedLoginCount { get; init; }
    /// <summary>Login is refused until this instant.</summary>
    public DateTime? LockedUntil { get; init; }
    /// <summary>Creation time.</summary>
    public DateTime CreatedAt { get; init; }
    /// <summary>Instagram account id (numeric string) when connected.</summary>
    public string? InstagramUserId { get; init; }
    /// <summary>Instagram handle when connected.</summary>
    public string? InstagramUsername { get; init; }
    /// <summary><c>business</c> / <c>creator</c> when known.</summary>
    public string? InstagramAccountType { get; init; }
    /// <summary>When the Instagram account was connected.</summary>
    public DateTime? InstagramConnectedAt { get; init; }
    /// <summary>Stored token status (<c>valid|expired|revoked|refresh_failed</c>), null without a token row.</summary>
    public string? InstagramTokenStatus { get; init; }
    /// <summary>Expiry of the stored Instagram token.</summary>
    public DateTime? InstagramTokenExpiresAt { get; init; }
    /// <summary>Last successful token refresh.</summary>
    public DateTime? InstagramTokenRefreshedAt { get; init; }
}

/// <summary>Values written when an Instagram account is connected. <see cref="AccessTokenProtected"/> is ciphertext.</summary>
public sealed record InstagramConnection(
    string InstagramUserId,
    string Username,
    string? AccountType,
    string AccessTokenProtected,
    DateTime ExpiresAt,
    DateTime Now);

/// <summary>Outcome of connecting an Instagram account.</summary>
public enum ConnectInstagramResult
{
    /// <summary>Account updated and token stored.</summary>
    Connected,
    /// <summary>No such creator.</summary>
    CreatorNotFound,
    /// <summary>The Instagram account already belongs to another creator.</summary>
    InstagramAccountTaken,
}

/// <summary>A refresh token row to insert (first token of a family, or a successor).</summary>
public sealed record NewRefreshToken(
    Guid TokenId,
    Guid FamilyId,
    int CreatorId,
    byte[] TokenHash,
    DateTime CreatedAt,
    DateTime ExpiresAt,
    string? UserAgent,
    string? IpAddress);

/// <summary>A refresh token row read under <c>SELECT … FOR UPDATE</c>, plus the owning account's active flag.</summary>
public sealed class LockedRefreshToken
{
    /// <summary>Primary key.</summary>
    public Guid TokenId { get; init; }
    /// <summary>Session id (<c>sid</c>).</summary>
    public Guid FamilyId { get; init; }
    /// <summary>Owner.</summary>
    public int CreatorId { get; init; }
    /// <summary>Absolute family expiry.</summary>
    public DateTime ExpiresAt { get; init; }
    /// <summary>Set once the token has been exchanged for a successor.</summary>
    public DateTime? RotatedAt { get; init; }
    /// <summary>Successor token id.</summary>
    public Guid? ReplacedBy { get; init; }
    /// <summary>Set when the token (family) was revoked.</summary>
    public DateTime? RevokedAt { get; init; }
    /// <summary>Time-limited Data Protection ciphertext of the successor's raw value, available for one grace use.</summary>
    public string? SuccessorTokenProtected { get; init; }
    /// <summary>Whether the owning account is active.</summary>
    public bool AccountActive { get; init; }
}

/// <summary>An active session (refresh-token family) as shown to its owner.</summary>
public sealed class SessionSummary
{
    /// <summary>Family id (= <c>sid</c>).</summary>
    public Guid SessionId { get; init; }
    /// <summary>Login time.</summary>
    public DateTime CreatedAt { get; init; }
    /// <summary>Most recent refresh.</summary>
    public DateTime LastUsedAt { get; init; }
    /// <summary>User agent recorded at the most recent refresh/login (truncated).</summary>
    public string? UserAgent { get; init; }
}

/// <summary>An Instagram token claimed by the refresh job.</summary>
public sealed class DueInstagramToken
{
    /// <summary>Owner.</summary>
    public int CreatorId { get; init; }
    /// <summary>Current ciphertext; also used as an optimistic-concurrency guard on update.</summary>
    public string AccessTokenProtected { get; init; } = string.Empty;
    /// <summary>Current expiry.</summary>
    public DateTime ExpiresAt { get; init; }
    /// <summary>Consecutive transient failures so far.</summary>
    public int RefreshFailures { get; init; }
}
