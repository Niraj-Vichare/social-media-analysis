using Dapper;
using Enterprise.CommentService.Models;
using Enterprise.CommentService.Models.DTOs;
using Enterprise.CommentService.Models.Entities;
using Enterprise.CommentService.Models.Enums;
using Npgsql;
using System.Text.Json;

namespace Enterprise.CommentService.Repositories
{
    public class CommentRepository : ICommentRepository
    {
        private readonly string _connectionString;

        public CommentRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Missing connection string 'DefaultConnection'");
        }

        // Writes

        public async Task InsertRawCommentAsync(RawComment comment, CancellationToken ct = default)
        {
            const string sql = """
                INSERT INTO comments.raw_comments (
                    comment_id,
                    instagram_comment_id,
                    post_id,
                    creator_id,
                    username,
                    user_id,
                    text,
                    parent_comment_id,
                    ingested_at,
                    created_at
                ) VALUES (
                    @CommentId,
                    @InstagramCommentId,
                    @PostId,
                    @CreatorId,
                    @Username,
                    @UserId,
                    @Text,
                    @ParentCommentId,
                    @IngestedAt,
                    @CreatedAt
                )
                ON CONFLICT (instagram_comment_id) DO NOTHING;
                """;

            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.ExecuteAsync(sql, comment);
        }

        public async Task InsertEnrichedCommentAsync(EnrichedComment comment, CancellationToken ct = default)
        {
            const string sql = """
                INSERT INTO comments.enriched_comments (
                    enriched_id,
                    comment_id,
                    creator_id,
                    language,
                    language_confidence,
                    spam_score,
                    is_spam,
                    signal_scores,
                    moderation_status,
                    enriched_at
                ) VALUES (
                    @EnrichedId,
                    @CommentId,
                    @CreatorId,
                    @Language,
                    @LanguageConfidence,
                    @SpamScore,
                    @IsSpam,
                    @SignalScores::jsonb,
                    @ModerationStatus,
                    @EnrichedAt
                )
                ON CONFLICT (comment_id) DO UPDATE SET
                    spam_score        = EXCLUDED.spam_score,
                    is_spam           = EXCLUDED.is_spam,
                    signal_scores     = EXCLUDED.signal_scores,
                    moderation_status = EXCLUDED.moderation_status,
                    enriched_at       = EXCLUDED.enriched_at;
                """;

            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.ExecuteAsync(sql, new
            {
                comment.EnrichedId,
                comment.CommentId,
                comment.CreatorId,
                comment.Language,
                comment.LanguageConfidence,
                comment.SpamScore,
                comment.IsSpam,
                comment.SignalScores,
                ModerationStatus = comment.ModerationStatus.ToString().ToLower(),
                comment.EnrichedAt
            });
        }

        public async Task InsertContentClassificationAsync(ContentClassification classification, CancellationToken ct = default)
        {
            const string sql = """
                INSERT INTO comments.content_classifications (
                    classification_id,
                    comment_id,
                    creator_id,
                    labels,
                    primary_label,
                    primary_score,
                    sentiment_score,
                    sentiment_label,
                    tier_used,
                    model_version,
                    latency_ms,
                    classified_at
                ) VALUES (
                    @ClassificationId,
                    @CommentId,
                    @CreatorId,
                    @Labels::jsonb,
                    @PrimaryLabel,
                    @PrimaryScore,
                    @SentimentScore,
                    @SentimentLabel,
                    @TierUsed,
                    @ModelVersion,
                    @LatencyMs,
                    @ClassifiedAt
                )
                ON CONFLICT (comment_id) DO UPDATE SET
                    labels        = EXCLUDED.labels,
                    primary_label = EXCLUDED.primary_label,
                    primary_score = EXCLUDED.primary_score,
                    tier_used     = EXCLUDED.tier_used,
                    classified_at = EXCLUDED.classified_at;
                """;

            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.ExecuteAsync(sql, new
            {
                classification.ClassificationId,
                classification.CommentId,
                classification.CreatorId,
                classification.Labels,
                PrimaryLabel = classification.PrimaryLabel.ToString().ToLower(),
                classification.PrimaryScore,
                classification.SentimentScore,
                classification.SentimentLabel,
                TierUsed = classification.TierUsed.ToString().ToLower(),
                classification.ModelVersion,
                classification.LatencyMs,
                classification.ClassifiedAt
            });
        }

        public async Task InsertModerationQueueEntryAsync(ModerationQueueEntry entry, CancellationToken ct = default)
        {
            const string sql = """
                INSERT INTO moderation.queue (
                    queue_id,
                    comment_id,
                    creator_id,
                    spam_score,
                    reason,
                    status,
                    created_at
                ) VALUES (
                    @QueueId,
                    @CommentId,
                    @CreatorId,
                    @SpamScore,
                    @Reason,
                    @Status,
                    @CreatedAt
                )
                ON CONFLICT (comment_id) DO NOTHING;
                """;

            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.ExecuteAsync(sql, new
            {
                entry.QueueId,
                entry.CommentId,
                entry.CreatorId,
                entry.SpamScore,
                entry.Reason,
                Status = entry.Status.ToString().ToLower(),
                entry.CreatedAt
            });
        }

        public async Task UpdateModerationVerdictAsync(
            int queueId,
            ModerationVerdictRequest request,
            CancellationToken ct = default)
        {
            const string sql = """
                UPDATE moderation.queue
                SET
                    status      = @Status,
                    reviewed_by = @ReviewedBy,
                    reviewed_at = NOW()
                WHERE queue_id = @QueueId;
                """;

            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.ExecuteAsync(sql, new
            {
                QueueId = queueId,
                Status = request.Verdict == ModerationVerdict.ConfirmedSpam
                                ? "confirmed_spam"
                                : "false_positive",
                request.ReviewedBy
            });
        }

        // Reads

        public async Task<bool> CommentExistsAsync(string instagramCommentId)
        {
            const string sql = """
                SELECT EXISTS(
                    SELECT 1
                    FROM comments.raw_comments
                    WHERE instagram_comment_id = @InstagramCommentId
                );
                """;

            await using var connection = new NpgsqlConnection(_connectionString);
            return await connection.ExecuteScalarAsync<bool>(
                sql, new { InstagramCommentId = instagramCommentId });
        }

        public async Task<(List<CommentDto> Items, int Total)> GetCommentsAsync(
            CommentQueryParameters parameters)
        {
            var sortColumn = parameters.SortBy switch
            {
                SortBy.CreatedAt => "r.created_at",
                SortBy.SpamScore => "e.spam_score",
                SortBy.Username => "r.username",
                SortBy.Language => "e.language",
                _ => "r.created_at"
            };

            var sortDirection = parameters.IsDescending ? "DESC" : "ASC";
            var offset = (parameters.PageNumber - 1) * parameters.PageSize;

            var sql = $"""
                SELECT
                    r.comment_id          AS CommentId,
                    r.post_id             AS PostId,
                    r.creator_id          AS CreatorId,
                    r.username            AS Username,
                    r.text                AS Text,
                    r.parent_comment_id   AS ParentCommentId,
                    r.created_at          AS CreatedAt,
                    e.language            AS Language,
                    e.language_confidence AS LanguageConfidence,
                    e.spam_score          AS SpamScore,
                    e.is_spam             AS IsSpam,
                    e.moderation_status   AS ModerationStatus,
                    c.primary_label       AS PrimaryLabel,
                    c.primary_score       AS PrimaryScore,
                    c.tier_used           AS TierUsed,
                    COUNT(*) OVER()       AS TotalCount
                FROM comments.raw_comments r
                LEFT JOIN comments.enriched_comments e
                       ON e.comment_id = r.comment_id
                LEFT JOIN comments.content_classifications c
                       ON c.comment_id = r.comment_id
                WHERE r.creator_id = @CreatorId
                  AND (@Filter IS NULL
                       OR r.text     ILIKE @Filter
                       OR r.username ILIKE @Filter)
                  AND (@IsSpam IS NULL OR e.is_spam = @IsSpam)
                ORDER BY {sortColumn} {sortDirection}
                LIMIT  @PageSize
                OFFSET @Offset;
                """;

            var items = new List<CommentDto>();
            var total = 0;

            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.OpenAsync();

            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.AddWithValue("@CreatorId", parameters.CreatorId);
            command.Parameters.AddWithValue("@Filter",
                parameters.Filter != null
                    ? $"%{parameters.Filter}%"
                    : DBNull.Value);
            command.Parameters.AddWithValue("@IsSpam",
                parameters.IsSpam.HasValue
                    ? parameters.IsSpam.Value
                    : DBNull.Value);
            command.Parameters.AddWithValue("@PageSize", parameters.PageSize);
            command.Parameters.AddWithValue("@Offset", offset);

            await using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                if (total == 0)
                    total = reader.GetInt32(reader.GetOrdinal("TotalCount"));

                items.Add(new CommentDto
                {
                    CommentId = reader.GetInt32(reader.GetOrdinal("CommentId")),
                    PostId = reader.GetGuid(reader.GetOrdinal("PostId")),
                    CreatorId = reader.GetInt32(reader.GetOrdinal("CreatorId")),
                    Username = reader.GetString(reader.GetOrdinal("Username")),
                    Text = reader.GetString(reader.GetOrdinal("Text")),
                    ParentCommentId = reader.IsDBNull(reader.GetOrdinal("ParentCommentId"))
                                        ? null
                                        : reader.GetGuid(reader.GetOrdinal("ParentCommentId")),
                    CreatedAt = reader.GetFieldValue<DateTimeOffset>(reader.GetOrdinal("CreatedAt")),
                    Language = reader.IsDBNull(reader.GetOrdinal("Language"))
                                        ? string.Empty
                                        : reader.GetString(reader.GetOrdinal("Language")),
                    LanguageConfidence = reader.IsDBNull(reader.GetOrdinal("LanguageConfidence"))
                                        ? 0
                                        : reader.GetDecimal(reader.GetOrdinal("LanguageConfidence")),
                    SpamScore = reader.IsDBNull(reader.GetOrdinal("SpamScore"))
                                        ? 0
                                        : reader.GetDecimal(reader.GetOrdinal("SpamScore")),
                    IsSpam = !reader.IsDBNull(reader.GetOrdinal("IsSpam"))
                                        && reader.GetBoolean(reader.GetOrdinal("IsSpam")),
                    ModerationStatus = reader.IsDBNull(reader.GetOrdinal("ModerationStatus"))
                                        ? ModerationStatus.Pending
                                        : Enum.Parse<ModerationStatus>(
                                            reader.GetString(reader.GetOrdinal("ModerationStatus")),
                                            ignoreCase: true),
                    PrimaryLabel = reader.IsDBNull(reader.GetOrdinal("PrimaryLabel"))
                                        ? null
                                        : Enum.Parse<ContentLabel>(
                                            reader.GetString(reader.GetOrdinal("PrimaryLabel")),
                                            ignoreCase: true),
                    PrimaryScore = reader.IsDBNull(reader.GetOrdinal("PrimaryScore"))
                                        ? null
                                        : reader.GetDecimal(reader.GetOrdinal("PrimaryScore")),
                    TierUsed = reader.IsDBNull(reader.GetOrdinal("TierUsed"))
                                        ? null
                                        : Enum.Parse<TierUsed>(
                                            reader.GetString(reader.GetOrdinal("TierUsed")),
                                            ignoreCase: true)
                });
            }

            return (items, total);
        }

        public async Task<(List<SpamCommentDto> Items, int Total)> GetSpamCommentsAsync(
            CommentQueryParameters parameters)
        {
            var sortColumn = parameters.SortBy switch
            {
                SortBy.CreatedAt => "r.created_at",
                SortBy.SpamScore => "e.spam_score",
                SortBy.Username => "r.username",
                SortBy.Language => "e.language",
                _ => "e.spam_score"
            };

            var sortDirection = parameters.IsDescending ? "DESC" : "ASC";
            var offset = (parameters.PageNumber - 1) * parameters.PageSize;

            var sql = $"""
                SELECT
                    r.comment_id      AS CommentId,
                    r.creator_id      AS CreatorId,
                    r.username        AS Username,
                    r.text            AS Text,
                    r.created_at      AS CreatedAt,
                    e.spam_score      AS SpamScore,
                    e.is_spam         AS IsSpam,
                    e.signal_scores   AS SignalScoresRaw,
                    e.enriched_at     AS EnrichedAt,
                    COUNT(*) OVER()   AS TotalCount
                FROM comments.raw_comments r
                INNER JOIN comments.enriched_comments e
                        ON e.comment_id = r.comment_id
                WHERE r.creator_id = @CreatorId
                  AND e.is_spam    = TRUE
                  AND (@Filter IS NULL
                       OR r.text     ILIKE @Filter
                       OR r.username ILIKE @Filter)
                ORDER BY {sortColumn} {sortDirection}
                LIMIT  @PageSize
                OFFSET @Offset;
                """;

            var items = new List<SpamCommentDto>();
            var total = 0;

            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.OpenAsync();

            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.AddWithValue("@CreatorId", parameters.CreatorId);
            command.Parameters.AddWithValue("@Filter",
                parameters.Filter != null
                    ? $"%{parameters.Filter}%"
                    : DBNull.Value);
            command.Parameters.AddWithValue("@PageSize", parameters.PageSize);
            command.Parameters.AddWithValue("@Offset", offset);

            await using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                if (total == 0)
                    total = reader.GetInt32(reader.GetOrdinal("TotalCount"));

                var signalScoresRaw = reader.IsDBNull(reader.GetOrdinal("SignalScoresRaw"))
                    ? "{}"
                    : reader.GetString(reader.GetOrdinal("SignalScoresRaw"));

                var signalScores = JsonSerializer.Deserialize<Dictionary<string, float>>(
                    signalScoresRaw) ?? new Dictionary<string, float>();

                items.Add(new SpamCommentDto
                {
                    CommentId = reader.GetInt32(reader.GetOrdinal("CommentId")),
                    CreatorId = reader.GetInt32(reader.GetOrdinal("CreatorId")),
                    Username = reader.GetString(reader.GetOrdinal("Username")),
                    Text = reader.GetString(reader.GetOrdinal("Text")),
                    CreatedAt = reader.GetFieldValue<DateTimeOffset>(reader.GetOrdinal("CreatedAt")),
                    SpamScore = reader.GetDecimal(reader.GetOrdinal("SpamScore")),
                    IsSpam = reader.GetBoolean(reader.GetOrdinal("IsSpam")),
                    EnrichedAt = reader.GetFieldValue<DateTimeOffset>(reader.GetOrdinal("EnrichedAt")),
                    SignalScores = signalScores,
                    TriggeredSignals = signalScores
                        .Where(s => s.Value > 0.5f)
                        .Select(s => s.Key)
                        .ToList()
                });
            }

            return (items, total);
        }

        public async Task<(List<ModerationItemDto> Items, int Total)> GetModerationQueueAsync(
            CommentQueryParameters parameters)
        {
            var offset = (parameters.PageNumber - 1) * parameters.PageSize;

            const string sql = """
                SELECT
                    q.queue_id        AS QueueId,
                    q.comment_id      AS CommentId,
                    q.creator_id      AS CreatorId,
                    q.spam_score      AS SpamScore,
                    q.reason          AS Reason,
                    q.status          AS Status,
                    q.created_at      AS CreatedAt,
                    r.username        AS Username,
                    r.text            AS Text,
                    c.primary_label   AS PrimaryLabel,
                    c.primary_score   AS PrimaryScore,
                    e.signal_scores   AS SignalScoresRaw,
                    COUNT(*) OVER()   AS TotalCount
                FROM moderation.queue q
                INNER JOIN comments.raw_comments r
                        ON r.comment_id = q.comment_id
                LEFT JOIN comments.enriched_comments e
                       ON e.comment_id = q.comment_id
                LEFT JOIN comments.content_classifications c
                       ON c.comment_id = q.comment_id
                WHERE q.creator_id = @CreatorId
                  AND q.status     = 'pending'
                ORDER BY q.spam_score DESC
                LIMIT  @PageSize
                OFFSET @Offset;
                """;

            var items = new List<ModerationItemDto>();
            var total = 0;

            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.OpenAsync();

            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.AddWithValue("@CreatorId", parameters.CreatorId);
            command.Parameters.AddWithValue("@PageSize", parameters.PageSize);
            command.Parameters.AddWithValue("@Offset", offset);

            await using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                if (total == 0)
                    total = reader.GetInt32(reader.GetOrdinal("TotalCount"));

                var signalScoresRaw = reader.IsDBNull(reader.GetOrdinal("SignalScoresRaw"))
                    ? "{}"
                    : reader.GetString(reader.GetOrdinal("SignalScoresRaw"));

                var signalScores = JsonSerializer.Deserialize<Dictionary<string, float>>(
                    signalScoresRaw) ?? new Dictionary<string, float>();

                items.Add(new ModerationItemDto
                {
                    QueueId = reader.GetInt32(reader.GetOrdinal("QueueId")),
                    CommentId = reader.GetInt32(reader.GetOrdinal("CommentId")),
                    CreatorId = reader.GetInt32(reader.GetOrdinal("CreatorId")),
                    SpamScore = reader.GetDecimal(reader.GetOrdinal("SpamScore")),
                    Reason = reader.GetString(reader.GetOrdinal("Reason")),
                    Status = reader.GetString(reader.GetOrdinal("Status")),
                    CreatedAt = reader.GetFieldValue<DateTimeOffset>(reader.GetOrdinal("CreatedAt")),
                    Username = reader.GetString(reader.GetOrdinal("Username")),
                    Text = reader.GetString(reader.GetOrdinal("Text")),
                    PrimaryLabel = reader.IsDBNull(reader.GetOrdinal("PrimaryLabel"))
                                    ? null
                                    : Enum.Parse<ContentLabel>(
                                        reader.GetString(reader.GetOrdinal("PrimaryLabel")),
                                        ignoreCase: true),
                    PrimaryScore = reader.IsDBNull(reader.GetOrdinal("PrimaryScore"))
                                    ? null
                                    : reader.GetDecimal(reader.GetOrdinal("PrimaryScore")),
                    SignalScores = signalScores
                });
            }

            return (items, total);
        }

        public async Task<Dictionary<string, float>> GetSignalBreakdownAsync(
            int creatorId, int commentId)
        {
            const string sql = """
                SELECT e.signal_scores
                FROM comments.enriched_comments e
                WHERE e.comment_id = @CommentId
                  AND e.creator_id = @CreatorId;
                """;

            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.OpenAsync();

            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.AddWithValue("@CommentId", commentId);
            command.Parameters.AddWithValue("@CreatorId", creatorId);

            var raw = await command.ExecuteScalarAsync() as string;

            if (string.IsNullOrEmpty(raw))
                return new Dictionary<string, float>();

            return JsonSerializer.Deserialize<Dictionary<string, float>>(raw)
                ?? new Dictionary<string, float>();
        }
    }
}