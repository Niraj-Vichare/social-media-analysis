using Dapper;
using Npgsql;
using static Enterprise.CreatorService.Data.DatabaseRegistration;

namespace Enterprise.CreatorService.Data;

/// <summary>Dapper/Npgsql implementation of <see cref="IInstagramTokenRepository"/>.</summary>
public sealed class InstagramTokenRepository(NpgsqlDataSource dataSource) : IInstagramTokenRepository
{
    /// <inheritdoc />
    public async Task<int> MarkExpiredAsync(DateTime now, CancellationToken ct)
    {
        const string sql = "UPDATE creators.instagram_tokens SET status = 'expired' WHERE status = 'valid' AND expires_at <= @Now;";
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition(sql, new { Now = Ts(now) }, cancellationToken: ct));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DueInstagramToken>> ClaimDueAsync(DateTime now, DateTime windowEnd, DateTime leaseUntil, int batchSize, CancellationToken ct)
    {
        // Claim = push next_refresh_attempt_at forward. SKIP LOCKED + the lease keep replicas from refreshing the same
        // token concurrently (BE-S-21); a crashed run simply lets the lease expire.
        const string sql = """
            UPDATE creators.instagram_tokens t
            SET next_refresh_attempt_at = @LeaseUntil
            WHERE t.creator_id IN (
                SELECT t2.creator_id
                FROM creators.instagram_tokens t2
                JOIN creators.accounts a ON a.creator_id = t2.creator_id
                WHERE t2.status = 'valid'
                  AND a.is_active
                  AND t2.expires_at > @Now
                  AND t2.expires_at <= @WindowEnd
                  AND (t2.next_refresh_attempt_at IS NULL OR t2.next_refresh_attempt_at <= @Now)
                ORDER BY t2.expires_at
                LIMIT @Batch
                FOR UPDATE OF t2 SKIP LOCKED)
            RETURNING t.creator_id AS CreatorId, t.access_token_protected AS AccessTokenProtected,
                      t.expires_at AS ExpiresAt, t.refresh_failures AS RefreshFailures;
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<DueInstagramToken>(new CommandDefinition(sql,
            new { Now = Ts(now), WindowEnd = Ts(windowEnd), LeaseUntil = Ts(leaseUntil), Batch = batchSize }, cancellationToken: ct));
        return rows.AsList();
    }

    /// <inheritdoc />
    public async Task<bool> SaveRefreshedAsync(int creatorId, string expectedProtected, string newProtected, DateTime newExpiresAt, DateTime now, CancellationToken ct)
    {
        const string sql = """
            UPDATE creators.instagram_tokens
            SET access_token_protected = @NewProtected, expires_at = @ExpiresAt, refreshed_at = @Now,
                status = 'valid', refresh_failures = 0, next_refresh_attempt_at = NULL
            WHERE creator_id = @CreatorId AND access_token_protected = @Expected;
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.ExecuteAsync(new CommandDefinition(sql, new
        {
            CreatorId = creatorId, Expected = expectedProtected, NewProtected = newProtected, ExpiresAt = Ts(newExpiresAt), Now = Ts(now),
        }, cancellationToken: ct));
        return rows > 0;
    }

    /// <inheritdoc />
    public async Task RecordTransientFailureAsync(int creatorId, string expectedProtected, DateTime nextAttemptAt, CancellationToken ct)
    {
        const string sql = """
            UPDATE creators.instagram_tokens
            SET refresh_failures = refresh_failures + 1, next_refresh_attempt_at = @Next
            WHERE creator_id = @CreatorId AND access_token_protected = @Expected;
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(sql,
            new { CreatorId = creatorId, Expected = expectedProtected, Next = Ts(nextAttemptAt) }, cancellationToken: ct));
    }

    /// <inheritdoc />
    public async Task MarkRefreshFailedAsync(int creatorId, string expectedProtected, CancellationToken ct)
    {
        const string sql = """
            UPDATE creators.instagram_tokens
            SET status = 'refresh_failed', refresh_failures = refresh_failures + 1, next_refresh_attempt_at = NULL
            WHERE creator_id = @CreatorId AND access_token_protected = @Expected;
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(sql, new { CreatorId = creatorId, Expected = expectedProtected }, cancellationToken: ct));
    }
}
