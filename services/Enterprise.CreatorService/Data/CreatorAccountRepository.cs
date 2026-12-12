using Dapper;
using Npgsql;
using static Enterprise.CreatorService.Data.DatabaseRegistration;

namespace Enterprise.CreatorService.Data;

/// <summary>Dapper/Npgsql implementation of <see cref="ICreatorAccountRepository"/> over the V001 schema.</summary>
public sealed class CreatorAccountRepository(NpgsqlDataSource dataSource) : ICreatorAccountRepository
{
    private const string SelectAccount = """
        SELECT a.creator_id             AS CreatorId,
               a.email::text            AS Email,
               a.password_hash          AS PasswordHash,
               a.display_name           AS DisplayName,
               a.is_active              AS IsActive,
               a.failed_login_count     AS FailedLoginCount,
               a.locked_until           AS LockedUntil,
               a.created_at             AS CreatedAt,
               a.instagram_user_id      AS InstagramUserId,
               a.instagram_username     AS InstagramUsername,
               a.instagram_account_type AS InstagramAccountType,
               a.instagram_connected_at AS InstagramConnectedAt,
               t.status                 AS InstagramTokenStatus,
               t.expires_at             AS InstagramTokenExpiresAt,
               t.refreshed_at           AS InstagramTokenRefreshedAt
        FROM creators.accounts a
        LEFT JOIN creators.instagram_tokens t ON t.creator_id = a.creator_id
        """;

    /// <inheritdoc />
    public async Task<int?> CreateAsync(string email, string passwordHash, string displayName, DateTime now, CancellationToken ct)
    {
        // ON CONFLICT on the citext unique key: a duplicate (in any letter case) returns no row instead of throwing.
        const string sql = """
            INSERT INTO creators.accounts (email, password_hash, display_name, created_at, updated_at)
            VALUES (@Email, @PasswordHash, @DisplayName, @Now, @Now)
            ON CONFLICT (email) DO NOTHING
            RETURNING creator_id;
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(sql,
            new { Email = email, PasswordHash = passwordHash, DisplayName = displayName, Now = Ts(now) }, cancellationToken: ct));
    }

    /// <inheritdoc />
    public Task<CreatorAccount?> GetByIdAsync(int creatorId, CancellationToken ct) =>
        QueryAccountAsync($"{SelectAccount} WHERE a.creator_id = @Value", creatorId, ct);

    /// <inheritdoc />
    public Task<CreatorAccount?> GetByEmailAsync(string email, CancellationToken ct) =>
        // Cast the parameter: Npgsql sends text, and citext = text would fall back to case-sensitive text equality.
        QueryAccountAsync($"{SelectAccount} WHERE a.email = @Value::citext", email, ct);

    /// <inheritdoc />
    public Task<CreatorAccount?> GetByInstagramUserIdAsync(string instagramUserId, CancellationToken ct) =>
        QueryAccountAsync($"{SelectAccount} WHERE a.instagram_user_id = @Value", instagramUserId, ct);

    private async Task<CreatorAccount?> QueryAccountAsync<T>(string sql, T value, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<CreatorAccount>(new CommandDefinition(sql, new { Value = value }, cancellationToken: ct));
    }

    /// <inheritdoc />
    public async Task RecordFailedLoginAsync(int creatorId, int maxFailures, DateTime lockUntil, DateTime now, CancellationToken ct)
    {
        // Single atomic statement: concurrent failures cannot lose increments. SET expressions see the old row values.
        const string sql = """
            UPDATE creators.accounts
            SET failed_login_count = CASE WHEN failed_login_count + 1 >= @Max THEN 0 ELSE failed_login_count + 1 END,
                locked_until       = CASE WHEN failed_login_count + 1 >= @Max THEN @LockUntil ELSE locked_until END,
                updated_at         = @Now
            WHERE creator_id = @CreatorId;
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(sql,
            new { CreatorId = creatorId, Max = maxFailures, LockUntil = Ts(lockUntil), Now = Ts(now) }, cancellationToken: ct));
    }

    /// <inheritdoc />
    public async Task RecordSuccessfulLoginAsync(int creatorId, string? rehashedPassword, DateTime now, CancellationToken ct)
    {
        // The WHERE clause avoids a write on the common path (nothing to reset, no rehash).
        const string sql = """
            UPDATE creators.accounts
            SET failed_login_count = 0,
                locked_until       = NULL,
                password_hash      = COALESCE(@Rehash, password_hash),
                updated_at         = @Now
            WHERE creator_id = @CreatorId
              AND (failed_login_count <> 0 OR locked_until IS NOT NULL OR @Rehash IS NOT NULL);
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(sql,
            new { CreatorId = creatorId, Rehash = rehashedPassword, Now = Ts(now) }, cancellationToken: ct));
    }

    /// <inheritdoc />
    public async Task<bool> UpdateDisplayNameAsync(int creatorId, string displayName, DateTime now, CancellationToken ct)
    {
        const string sql = "UPDATE creators.accounts SET display_name = @DisplayName, updated_at = @Now WHERE creator_id = @CreatorId;";
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.ExecuteAsync(new CommandDefinition(sql,
            new { CreatorId = creatorId, DisplayName = displayName, Now = Ts(now) }, cancellationToken: ct));
        return rows > 0;
    }

    /// <inheritdoc />
    public async Task ChangePasswordAsync(int creatorId, string passwordHash, Guid? keepSessionId, DateTime now, CancellationToken ct)
    {
        const string updatePassword = """
            UPDATE creators.accounts
            SET password_hash = @PasswordHash, failed_login_count = 0, locked_until = NULL, updated_at = @Now
            WHERE creator_id = @CreatorId;
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(updatePassword,
            new { CreatorId = creatorId, PasswordHash = passwordHash, Now = Ts(now) }, tx, cancellationToken: ct));
        await conn.ExecuteAsync(new CommandDefinition(RefreshTokenStore.RevokeAllSql,
            new { CreatorId = creatorId, Except = keepSessionId, Reason = "password_changed", Now = Ts(now) }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
    }

    /// <inheritdoc />
    public async Task<ConnectInstagramResult> ConnectInstagramAsync(int creatorId, InstagramConnection c, CancellationToken ct)
    {
        const string updateAccount = """
            UPDATE creators.accounts
            SET instagram_user_id = @InstagramUserId, instagram_username = @Username, instagram_account_type = @AccountType,
                instagram_connected_at = @Now, updated_at = @Now
            WHERE creator_id = @CreatorId;
            """;
        const string upsertToken = """
            INSERT INTO creators.instagram_tokens
                (creator_id, access_token_protected, expires_at, status, refresh_failures, refreshed_at, created_at, next_refresh_attempt_at)
            VALUES (@CreatorId, @Protected, @ExpiresAt, 'valid', 0, NULL, @Now, NULL)
            ON CONFLICT (creator_id) DO UPDATE
            SET access_token_protected = EXCLUDED.access_token_protected,
                expires_at = EXCLUDED.expires_at,
                status = 'valid',
                refresh_failures = 0,
                refreshed_at = NULL,
                next_refresh_attempt_at = NULL;
            """;

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        try
        {
            var rows = await conn.ExecuteAsync(new CommandDefinition(updateAccount, new
            {
                CreatorId = creatorId, c.InstagramUserId, c.Username, c.AccountType, Now = Ts(c.Now),
            }, tx, cancellationToken: ct));
            if (rows == 0)
                return ConnectInstagramResult.CreatorNotFound; // disposal rolls back

            await conn.ExecuteAsync(new CommandDefinition(upsertToken, new
            {
                CreatorId = creatorId, Protected = c.AccessTokenProtected, ExpiresAt = Ts(c.ExpiresAt), Now = Ts(c.Now),
            }, tx, cancellationToken: ct));
            await tx.CommitAsync(ct);
            return ConnectInstagramResult.Connected;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // instagram_user_id is UNIQUE: the Instagram account belongs to another creator.
            return ConnectInstagramResult.InstagramAccountTaken;
        }
    }

    /// <inheritdoc />
    public async Task<bool> DisconnectInstagramAsync(int creatorId, DateTime now, CancellationToken ct)
    {
        const string clearAccount = """
            UPDATE creators.accounts
            SET instagram_user_id = NULL, instagram_username = NULL, instagram_account_type = NULL,
                instagram_connected_at = NULL, updated_at = @Now
            WHERE creator_id = @CreatorId;
            """;
        const string deleteToken = "DELETE FROM creators.instagram_tokens WHERE creator_id = @CreatorId;";

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var rows = await conn.ExecuteAsync(new CommandDefinition(clearAccount, new { CreatorId = creatorId, Now = Ts(now) }, tx, cancellationToken: ct));
        if (rows == 0)
            return false;
        await conn.ExecuteAsync(new CommandDefinition(deleteToken, new { CreatorId = creatorId }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return true;
    }
}
