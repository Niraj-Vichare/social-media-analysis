using Enterprise.Shared.Kafka;
using Enterprise.IngestionService.Models;
using Npgsql;
using Dapper;

namespace Enterprise.IngestionService.Services
{
    public class WebhookService : IWebhookService
    {
        private readonly ICreatorServiceClient _creatorServiceClient;
        private readonly IKafkaProducer _kafkaProducer;
        private readonly ILogger _logger;
        private readonly string _connectionString;
        public WebhookService(
            IKafkaProducer producer,
            ICreatorServiceClient creatorClient,
            IConfiguration configuration,
            ILogger<WebhookService> logger)
        {
            _kafkaProducer = producer;
            _creatorServiceClient = creatorClient;
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Missing DefaultConnection");
            _logger = logger;
        }
        public async Task ProcessAsync(WebhookPayload payload, CancellationToken ct = default)
        {
            foreach (var entry in payload.Entry)
            {
                _logger.LogInformation("Processing entry with id: {Id} and time: {Time}", entry.Id, entry.Time);
                foreach (var change in entry.Changes)
                {
                    _logger.LogInformation("Processing change with field: {Field} and value: {Value}", change.Field, change.Value);
                    if (change.Field != "comments") continue;

                    await ProcessCommentAsync(change.Value, ct);
                    // Here you would add logic to process the entry, e.g., send it to Kafka or call the creator service
                }
            }
        }

        private async Task ProcessCommentAsync(WebhookCommentValue comment, CancellationToken ct)
        {
            // Step 1 — Validate creator exists and is active via gRPC
            var creator = await _creatorServiceClient.ValidateCreatorAsync(comment.From.UserId);

            if (!creator.IsValid || !creator.IsActive)
            {
                _logger.LogWarning("Skipping comment from unknown/inactive creator {UserId}",comment.From.UserId);
                return;
            }

            // Step 2 — Write raw_comment to Postgres
            // SERIAL primary key — DB returns the generated CommentId
            const string sql = """
                INSERT INTO comments.raw_comments (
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
                ON CONFLICT (instagram_comment_id) DO NOTHING
                RETURNING comment_id;
                """;

            await using var conn = new NpgsqlConnection(_connectionString);

            var commentId = await conn.ExecuteScalarAsync<int?>(sql, new
            {
                InstagramCommentId = comment.CommentId,
                PostId = comment.Media.MediaId,
                CreatorId = creator.CreatorId,
                Username = comment.From.Username,
                UserId = comment.From.UserId,
                Text = comment.Text,
                ParentCommentId = comment.ParentId,
                IngestedAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.Parse(comment.Timestamp)
            });

            // ON CONFLICT DO NOTHING returns null — duplicate, skip
            if (commentId is null)
            {
                _logger.LogWarning(
                    "Duplicate comment {InstagramCommentId} skipped",
                    comment.CommentId);
                return;
            }

            // Step 3 — Publish to Kafka comments.raw
            var message = new RawCommentMessage
            {
                CommentId = commentId.Value,
                InstagramCommentId = comment.CommentId,
                CreatorId = Convert.ToInt32(creator.CreatorId),
                InstagramUserId = comment.From.UserId,
                PostInstagramId = comment.Media.MediaId,
                Username = comment.From.Username,
                Text = comment.Text,
                ParentCommentId = comment.ParentId,
                CreatedAt = DateTimeOffset.Parse(comment.Timestamp),
                IngestedAt = DateTimeOffset.UtcNow
            };

            await _kafkaProducer.PublishAsync("comments.raw",commentId.Value.ToString(),message);

            _logger.LogInformation("Comment {CommentId} ingested and published to Kafka",commentId.Value);
        }
    }
}
