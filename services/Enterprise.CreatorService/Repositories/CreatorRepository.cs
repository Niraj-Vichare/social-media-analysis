using Dapper;
using Enterprise.CreatorService.Models;
using Microsoft.AspNetCore.Http.HttpResults;
using Npgsql;

namespace Enterprise.CreatorService.Repositories
{
    public class CreatorRepository:ICreatorRepository
    {
        private readonly string _connectionString;
        private readonly IConfiguration  _configuration;    
        public CreatorRepository(string connectionString, IConfiguration configuration, ILogger<CreatorRepository> logger)
        {
            _configuration = configuration;
            _connectionString = configuration.GetConnectionString("DefaultConnection");
              
        }

        public async Task<bool> CreatorExistsAsync(string instagramUserId)
        {
            const string sql = """
                INSERT INTO creators.accounts (
                    creator_id, instagram_user_id, username,
                    email, account_type, is_active, connected_at
                ) VALUES (
                    @CreatorId, @InstagramUserId, @Username,
                    @Email, @AccountType, @IsActive, @ConnectedAt
                )
                ON CONFLICT (instagram_user_id) DO UPDATE SET
                    username     = EXCLUDED.username,
                    email        = EXCLUDED.email,
                    is_active    = TRUE,
                    connected_at = EXCLUDED.connected_at;
                """;

            await using var conn = new NpgsqlConnection(_connectionString);
            int rowAffected = await conn.ExecuteAsync(sql,conn);
            return rowAffected > 0;
        }

        public async Task DeactivateCreatorAsync(int creatorId, CancellationToken ct = default)
        {
            const string sql = """
                UPDATE creators.accounts
                SET is_active = FALSE
                WHERE creator_id = @CreatorId;
                """;

            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.ExecuteAsync(sql, new { CreatorId = creatorId });
        }

        public async Task<CreatorAccount?> GetByIdAsync(int creatorId)
        {
            const string sql = """
        SELECT
            creator_id        AS CreatorId,
            instagram_user_id AS InstagramUserId,
            username          AS Username,
            email             AS Email,
            account_type      AS AccountType,
            is_active         AS IsActive,
            connected_at      AS ConnectedAt
        FROM creators.accounts
        WHERE creator_id = @CreatorId;
        """;

            await using var conn = new NpgsqlConnection(_connectionString);

            return await conn.QuerySingleOrDefaultAsync<CreatorAccount>(
                sql,
                new { CreatorId = creatorId });
        }

        public async Task<CreatorAccount?> GetByInstagramUserIdAsync(
            string instagramUserId)
        {
            const string sql = """
                SELECT
                    creator_id          AS CreatorId,
                    instagram_user_id   AS InstagramUserId,
                    username            AS Username,
                    email               AS Email,
                    account_type        AS AccountType,
                    is_active           AS IsActive,
                    connected_at        AS ConnectedAt
                FROM creators.accounts
                WHERE instagram_user_id = @InstagramUserId;
                """;

            await using var conn = new NpgsqlConnection(_connectionString);
            return await conn.QuerySingleOrDefaultAsync<CreatorAccount>(
                sql, new { InstagramUserId = instagramUserId });
        }

        public async Task<List<CreatorToken>> GetExpiringTokensAsync(int withinHours = 24,CancellationToken ct = default)
        {
            const string sql = """
        SELECT
            t.token_id      AS TokenId,
            t.creator_id    AS CreatorId,
            t.access_token  AS AccessToken,
            t.expires_at    AS ExpiresAt,
            t.refreshed_at  AS RefreshedAt,
            t.is_valid      AS IsValid
        FROM creators.tokens t
        INNER JOIN creators.accounts a
            ON a.creator_id = t.creator_id
        WHERE
            t.is_valid = TRUE
            AND a.is_active = TRUE
            AND t.expires_at <= NOW() + INTERVAL '1 hour' * @WithinHours;
        """;

            var parameters = new
            {
                WithinHours = withinHours
            };

            await using var conn = new NpgsqlConnection(_connectionString);

            var result = await conn.QueryAsync<CreatorToken>(
                new CommandDefinition(
                    sql,
                    parameters,
                    cancellationToken: ct
                ));

            return result.AsList();
        }

        public async Task InvalidateTokenAsync(int creatorId, CancellationToken ct = default)
        {
            const string sql = """
                UPDATE creators.tokens
                SET is_valid = FALSE
                WHERE creator_id = @CreatorId;
                """;

            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.ExecuteAsync(sql, new { CreatorId = creatorId });
        }

        public async Task<int> InsertCreatorAsync(
    CreatorAccount creator,
    CancellationToken ct = default)
        {
            const string sql = """
        INSERT INTO creators.accounts (
            creator_id,
            instagram_user_id,
            username,
            email,
            account_type,
            is_active,
            connected_at
        )
        VALUES (
            @CreatorId,
            @InstagramUserId,
            @Username,
            @Email,
            @AccountType,
            @IsActive,
            @ConnectedAt
        )
        ON CONFLICT (instagram_user_id)
        DO UPDATE SET
            username     = EXCLUDED.username,
            email        = EXCLUDED.email,
            is_active    = TRUE,
            connected_at = EXCLUDED.connected_at
        RETURNING creator_id;
        """;

            await using var conn = new NpgsqlConnection(_connectionString);

            return await conn.QuerySingleAsync<int>(
                new CommandDefinition(
                    sql,
                    creator,
                    cancellationToken: ct
                )
            );
        }

        public async Task InsertTokenAsync(CreatorToken token, CancellationToken ct = default)
        {
            const string sql = """
                INSERT INTO creators.tokens (
                    token_id, creator_id, access_token,
                    expires_at, is_valid
                ) VALUES (
                    @TokenId, @CreatorId, @AccessToken,
                    @ExpiresAt, @IsValid
                );
                """;

            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.ExecuteAsync(sql, token);
        }

        public async Task<CreatorToken?> GetValidTokenAsync(int creatorId)
        {
            const string sql = """
                SELECT
                    token_id      AS TokenId,
                    creator_id    AS CreatorId,
                    access_token  AS AccessToken,
                    expires_at    AS ExpiresAt,
                    refreshed_at  AS RefreshedAt,
                    is_valid      AS IsValid
                FROM creators.tokens
                WHERE creator_id = @CreatorId
                  AND is_valid   = TRUE
                ORDER BY expires_at DESC
                LIMIT 1;
                """;

            await using var conn = new NpgsqlConnection(_connectionString);
            return await conn.QuerySingleOrDefaultAsync<CreatorToken>(
                sql, new { CreatorId = creatorId });
        }

        public async Task<bool> IsActiveAsync(int creatorId)
        {
            const string sql = """
                SELECT is_active
                FROM creators.accounts
                WHERE creator_id = @CreatorId;
                """;

            await using var conn = new NpgsqlConnection(_connectionString);
            return await conn.ExecuteScalarAsync<bool>(
                sql, new { CreatorId = creatorId });
        }

        public async Task UpdateTokenAsync(CreatorToken token, CancellationToken ct = default)
        {
            const string sql = """
        UPDATE creators.tokens
        SET
            access_token = @AccessToken,
            expires_at   = @ExpiresAt,
            refreshed_at = @RefreshedAt,
            is_valid     = @IsValid
        WHERE creator_id = @CreatorId
          AND is_valid   = TRUE;
        """;

            await using var conn = new NpgsqlConnection(_connectionString);

            await conn.ExecuteAsync(
                new CommandDefinition(
                    sql,
                    token,
                    cancellationToken: ct
                )
            );


        }
    }
}
