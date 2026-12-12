namespace Enterprise.CreatorService.Data;

/// <summary>
/// Persistence for <c>creators.accounts</c> and <c>creators.instagram_tokens</c>. Multi-statement operations run in
/// one transaction. All methods honour <see cref="CancellationToken"/>.
/// </summary>
public interface ICreatorAccountRepository
{
    /// <summary>Inserts a new account and returns its id, or <c>null</c> when the e-mail is already registered.</summary>
    Task<int?> CreateAsync(string email, string passwordHash, string displayName, DateTime now, CancellationToken ct);

    /// <summary>Loads an account (with Instagram state) by id.</summary>
    Task<CreatorAccount?> GetByIdAsync(int creatorId, CancellationToken ct);

    /// <summary>Loads an account by e-mail, case-insensitively.</summary>
    Task<CreatorAccount?> GetByEmailAsync(string email, CancellationToken ct);

    /// <summary>Loads an account by its connected Instagram user id.</summary>
    Task<CreatorAccount?> GetByInstagramUserIdAsync(string instagramUserId, CancellationToken ct);

    /// <summary>
    /// Atomically increments the failure counter. When it reaches <paramref name="maxFailures"/>, the account is locked
    /// until <paramref name="lockUntil"/> and the counter restarts at 0.
    /// </summary>
    Task RecordFailedLoginAsync(int creatorId, int maxFailures, DateTime lockUntil, DateTime now, CancellationToken ct);

    /// <summary>Clears the failure counter/lock and optionally stores an upgraded password hash.</summary>
    Task RecordSuccessfulLoginAsync(int creatorId, string? rehashedPassword, DateTime now, CancellationToken ct);

    /// <summary>Updates the display name. Returns false if the account does not exist.</summary>
    Task<bool> UpdateDisplayNameAsync(int creatorId, string displayName, DateTime now, CancellationToken ct);

    /// <summary>
    /// In one transaction: stores the new password hash, clears lockout state and revokes every session of the creator
    /// except <paramref name="keepSessionId"/>.
    /// </summary>
    Task ChangePasswordAsync(int creatorId, string passwordHash, Guid? keepSessionId, DateTime now, CancellationToken ct);

    /// <summary>In one transaction: sets the Instagram columns on the account and upserts the encrypted token.</summary>
    Task<ConnectInstagramResult> ConnectInstagramAsync(int creatorId, InstagramConnection connection, CancellationToken ct);

    /// <summary>In one transaction: clears the Instagram columns and deletes the token. Returns false if the creator does not exist.</summary>
    Task<bool> DisconnectInstagramAsync(int creatorId, DateTime now, CancellationToken ct);
}

/// <summary>
/// Persistence for <c>auth.refresh_tokens</c>. Rotation runs through <see cref="BeginAsync"/> so that the presented token
/// is row-locked (<c>SELECT … FOR UPDATE</c>) for the whole decision; concurrent refreshes of the same token serialise.
/// </summary>
public interface IRefreshTokenStore
{
    /// <summary>Inserts the first token of a new family (login).</summary>
    Task CreateAsync(NewRefreshToken token, CancellationToken ct);

    /// <summary>Starts a rotation unit of work (database transaction).</summary>
    Task<IRefreshTokenTransaction> BeginAsync(CancellationToken ct);

    /// <summary>Revokes the family that contains the token with this hash (logout). No-op if unknown.</summary>
    Task RevokeFamilyByTokenHashAsync(byte[] tokenHash, string reason, DateTime now, CancellationToken ct);

    /// <summary>Revokes one family owned by <paramref name="creatorId"/>. Returns false if it is not theirs or not active.</summary>
    Task<bool> RevokeSessionAsync(int creatorId, Guid sessionId, string reason, DateTime now, CancellationToken ct);

    /// <summary>Revokes every family of the creator, optionally sparing one.</summary>
    Task RevokeAllAsync(int creatorId, Guid? exceptSessionId, string reason, DateTime now, CancellationToken ct);

    /// <summary>Lists families that still have a usable (not revoked, not rotated, not expired) token.</summary>
    Task<IReadOnlyList<SessionSummary>> ListActiveSessionsAsync(int creatorId, DateTime now, CancellationToken ct);

    /// <summary>True if the session is neither revoked nor expired (used to reject access tokens of revoked sessions).</summary>
    Task<bool> IsSessionActiveAsync(int creatorId, Guid sessionId, DateTime now, CancellationToken ct);
}

/// <summary>One rotation decision. Disposing without <see cref="CommitAsync"/> rolls back.</summary>
public interface IRefreshTokenTransaction : IAsyncDisposable
{
    /// <summary>Reads and row-locks the token with this hash (null if unknown).</summary>
    Task<LockedRefreshToken?> LockByHashAsync(byte[] tokenHash, CancellationToken ct);

    /// <summary>Inserts the successor token.</summary>
    Task InsertSuccessorAsync(NewRefreshToken successor, CancellationToken ct);

    /// <summary>
    /// Marks <paramref name="tokenId"/> rotated to <paramref name="successorId"/> and stores the protected successor
    /// for the grace window. Clears any grace material left on the predecessor of <paramref name="tokenId"/>.
    /// </summary>
    Task MarkRotatedAsync(Guid tokenId, Guid successorId, string successorProtected, DateTime now, CancellationToken ct);

    /// <summary>Consumes the one-time grace (removes the protected successor).</summary>
    Task ConsumeGraceAsync(Guid tokenId, DateTime now, CancellationToken ct);

    /// <summary>Revokes every token of the family.</summary>
    Task RevokeFamilyAsync(Guid familyId, string reason, DateTime now, CancellationToken ct);

    /// <summary>Commits the unit of work.</summary>
    Task CommitAsync(CancellationToken ct);
}

/// <summary>Persistence used by the Instagram token refresh job.</summary>
public interface IInstagramTokenRepository
{
    /// <summary>Marks valid tokens past their expiry as <c>expired</c> (Instagram cannot refresh them). Returns rows changed.</summary>
    Task<int> MarkExpiredAsync(DateTime now, CancellationToken ct);

    /// <summary>
    /// Claims up to <paramref name="batchSize"/> valid tokens of active creators that expire before
    /// <paramref name="windowEnd"/> and are not in back-off, hiding them from other replicas until <paramref name="leaseUntil"/>.
    /// </summary>
    Task<IReadOnlyList<DueInstagramToken>> ClaimDueAsync(DateTime now, DateTime windowEnd, DateTime leaseUntil, int batchSize, CancellationToken ct);

    /// <summary>Stores a refreshed token if the row still holds <paramref name="expectedProtected"/>. Returns false if it changed meanwhile.</summary>
    Task<bool> SaveRefreshedAsync(int creatorId, string expectedProtected, string newProtected, DateTime newExpiresAt, DateTime now, CancellationToken ct);

    /// <summary>Records a transient failure (<c>refresh_failures++</c>) and schedules the next attempt.</summary>
    Task RecordTransientFailureAsync(int creatorId, string expectedProtected, DateTime nextAttemptAt, CancellationToken ct);

    /// <summary>Marks the token <c>refresh_failed</c> (Instagram rejected it as invalid).</summary>
    Task MarkRefreshFailedAsync(int creatorId, string expectedProtected, CancellationToken ct);
}
