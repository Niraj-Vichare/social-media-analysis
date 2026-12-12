using Dapper;
using Npgsql;
using static Enterprise.CreatorService.Data.DatabaseRegistration;

namespace Enterprise.CreatorService.Data;

/// <summary>Dapper/Npgsql implementation of <see cref="IRefreshTokenStore"/> over <c>auth.refresh_tokens</c>.</summary>
public sealed class RefreshTokenStore(NpgsqlDataSource dataSource) : IRefreshTokenStore
{
    internal const string RevokeAllSql = """
        UPDATE auth.refresh_tokens
        SET revoked_at = @Now, revoke_reason = @Reason, successor_token_protected = NULL
        WHERE creator_id = @CreatorId
          AND revoked_at IS NULL
          AND (@Except::uuid IS NULL OR family_id <> @Except::uuid);
        """;

    internal const string InsertSql = """
        INSERT INTO auth.refresh_tokens (token_id, family_id, creator_id, token_hash, created_at, expires_at, user_agent, ip_address)
        VALUES (@TokenId, @FamilyId, @CreatorId, @TokenHash, @CreatedAt, @ExpiresAt, @UserAgent, CAST(@IpAddress AS inet));
        """;

    internal const string RevokeFamilySql = """
        UPDATE auth.refresh_tokens
        SET revoked_at = @Now, revoke_reason = @Reason, successor_token_protected = NULL
        WHERE family_id = @FamilyId AND revoked_at IS NULL;
        """;

    internal static object InsertParameters(NewRefreshToken t) => new
    {
        t.TokenId, t.FamilyId, t.CreatorId, t.TokenHash,
        CreatedAt = Ts(t.CreatedAt), ExpiresAt = Ts(t.ExpiresAt), t.UserAgent, t.IpAddress,
    };

    /// <inheritdoc />
    public async Task CreateAsync(NewRefreshToken token, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(InsertSql, InsertParameters(token), cancellationToken: ct));
    }

    /// <inheritdoc />
    public async Task<IRefreshTokenTransaction> BeginAsync(CancellationToken ct)
    {
        var conn = await dataSource.OpenConnectionAsync(ct);
        try
        {
            var tx = await conn.BeginTransactionAsync(ct);
            return new PgRefreshTokenTransaction(conn, tx);
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
    }

    /// <inheritdoc />
    public async Task RevokeFamilyByTokenHashAsync(byte[] tokenHash, string reason, DateTime now, CancellationToken ct)
    {
        const string sql = """
            UPDATE auth.refresh_tokens
            SET revoked_at = @Now, revoke_reason = @Reason, successor_token_protected = NULL
            WHERE family_id = (SELECT family_id FROM auth.refresh_tokens WHERE token_hash = @Hash)
              AND revoked_at IS NULL;
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(sql, new { Hash = tokenHash, Reason = reason, Now = Ts(now) }, cancellationToken: ct));
    }

    /// <inheritdoc />
    public async Task<bool> RevokeSessionAsync(int creatorId, Guid sessionId, string reason, DateTime now, CancellationToken ct)
    {
        // creator_id in the predicate enforces tenancy: another creator's session id simply matches nothing (→ 404).
        const string sql = """
            UPDATE auth.refresh_tokens
            SET revoked_at = @Now, revoke_reason = @Reason, successor_token_protected = NULL
            WHERE family_id = @SessionId AND creator_id = @CreatorId AND revoked_at IS NULL AND expires_at > @Now;
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.ExecuteAsync(new CommandDefinition(sql,
            new { SessionId = sessionId, CreatorId = creatorId, Reason = reason, Now = Ts(now) }, cancellationToken: ct));
        return rows > 0;
    }

    /// <inheritdoc />
    public async Task RevokeAllAsync(int creatorId, Guid? exceptSessionId, string reason, DateTime now, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(RevokeAllSql,
            new { CreatorId = creatorId, Except = exceptSessionId, Reason = reason, Now = Ts(now) }, cancellationToken: ct));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SessionSummary>> ListActiveSessionsAsync(int creatorId, DateTime now, CancellationToken ct)
    {
        // A family is active while it holds a token that is neither revoked, rotated nor expired.
        const string sql = """
            SELECT family_id                                          AS SessionId,
                   MIN(created_at)                                    AS CreatedAt,
                   MAX(COALESCE(last_used_at, created_at))            AS LastUsedAt,
                   (ARRAY_AGG(user_agent ORDER BY created_at DESC))[1] AS UserAgent
            FROM auth.refresh_tokens
            WHERE creator_id = @CreatorId
            GROUP BY family_id
            HAVING BOOL_OR(revoked_at IS NULL AND rotated_at IS NULL AND expires_at > @Now)
            ORDER BY LastUsedAt DESC;
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<SessionSummary>(new CommandDefinition(sql, new { CreatorId = creatorId, Now = Ts(now) }, cancellationToken: ct));
        return rows.AsList();
    }

    /// <inheritdoc />
    public async Task<bool> IsSessionActiveAsync(int creatorId, Guid sessionId, DateTime now, CancellationToken ct)
    {
        const string sql = """
            SELECT EXISTS (
                SELECT 1 FROM auth.refresh_tokens
                WHERE family_id = @SessionId AND creator_id = @CreatorId AND revoked_at IS NULL AND expires_at > @Now);
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<bool>(new CommandDefinition(sql,
            new { SessionId = sessionId, CreatorId = creatorId, Now = Ts(now) }, cancellationToken: ct));
    }

    /// <summary>Rotation unit of work bound to one connection and transaction (READ COMMITTED + row lock).</summary>
    private sealed class PgRefreshTokenTransaction(NpgsqlConnection conn, NpgsqlTransaction tx) : IRefreshTokenTransaction
    {
        public Task<LockedRefreshToken?> LockByHashAsync(byte[] tokenHash, CancellationToken ct)
        {
            // FOR UPDATE OF t: a concurrent refresh with the same token blocks here until we commit, then re-reads the
            // updated row (rotated_at set) and takes the grace/reuse path instead of rotating a second time.
            const string sql = """
                SELECT t.token_id                  AS TokenId,
                       t.family_id                 AS FamilyId,
                       t.creator_id                AS CreatorId,
                       t.expires_at                AS ExpiresAt,
                       t.rotated_at                AS RotatedAt,
                       t.replaced_by               AS ReplacedBy,
                       t.revoked_at                AS RevokedAt,
                       t.successor_token_protected AS SuccessorTokenProtected,
                       a.is_active                 AS AccountActive
                FROM auth.refresh_tokens t
                JOIN creators.accounts a ON a.creator_id = t.creator_id
                WHERE t.token_hash = @Hash
                FOR UPDATE OF t;
                """;
            return conn.QuerySingleOrDefaultAsync<LockedRefreshToken>(new CommandDefinition(sql, new { Hash = tokenHash }, tx, cancellationToken: ct));
        }

        public Task InsertSuccessorAsync(NewRefreshToken successor, CancellationToken ct) =>
            conn.ExecuteAsync(new CommandDefinition(InsertSql, InsertParameters(successor), tx, cancellationToken: ct));

        public Task MarkRotatedAsync(Guid tokenId, Guid successorId, string successorProtected, DateTime now, CancellationToken ct)
        {
            const string sql = """
                UPDATE auth.refresh_tokens
                SET rotated_at = @Now, last_used_at = @Now, replaced_by = @SuccessorId, successor_token_protected = @Protected
                WHERE token_id = @TokenId;
                UPDATE auth.refresh_tokens
                SET successor_token_protected = NULL
                WHERE replaced_by = @TokenId AND successor_token_protected IS NOT NULL;
                """;
            return conn.ExecuteAsync(new CommandDefinition(sql,
                new { TokenId = tokenId, SuccessorId = successorId, Protected = successorProtected, Now = Ts(now) }, tx, cancellationToken: ct));
        }

        public Task ConsumeGraceAsync(Guid tokenId, DateTime now, CancellationToken ct)
        {
            const string sql = "UPDATE auth.refresh_tokens SET successor_token_protected = NULL, last_used_at = @Now WHERE token_id = @TokenId;";
            return conn.ExecuteAsync(new CommandDefinition(sql, new { TokenId = tokenId, Now = Ts(now) }, tx, cancellationToken: ct));
        }

        public Task RevokeFamilyAsync(Guid familyId, string reason, DateTime now, CancellationToken ct) =>
            conn.ExecuteAsync(new CommandDefinition(RevokeFamilySql, new { FamilyId = familyId, Reason = reason, Now = Ts(now) }, tx, cancellationToken: ct));

        public Task CommitAsync(CancellationToken ct) => tx.CommitAsync(ct);

        public async ValueTask DisposeAsync()
        {
            // Disposing an uncommitted NpgsqlTransaction rolls it back.
            await tx.DisposeAsync();
            await conn.DisposeAsync();
        }
    }
}
