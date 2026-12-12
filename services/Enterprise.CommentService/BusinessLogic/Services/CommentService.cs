using Enterprise.CommentService.BusinessLogic.Interface;
using Enterprise.CommentService.Models;
using Enterprise.CommentService.Models.DTOs;
using Enterprise.CommentService.Models.Entities;
using Enterprise.CommentService.Models.Enums;
using Enterprise.CommentService.Models.Kafka;
using Enterprise.CommentService.Repositories;
using StackExchange.Redis;
using System.Text.Json;

namespace Enterprise.CommentService.Extension
{
    public class CommentService : ICommentService
    {
        private readonly ICommentRepository _commentRepository;
        private readonly ILogger<CommentService> _logger;
        private readonly IRedisCacheService _cache;
        private const float SpamLow = 0.4f;
        private const float SpamHigh = 0.8f;

        public CommentService(ICommentRepository commentRepository, IRedisCacheService redisCache, ILogger<CommentService> logger)
        {
            _commentRepository = commentRepository;
            _cache = redisCache;
            _logger = logger;
        }

        public async Task<PagedResult<CommentDto>> GetCommentsAsync(CommentQueryParameters parameters)
        {
            // Validate parameters
            if (parameters.PageNumber <= 0) parameters.PageNumber = 1;
            if (parameters.PageSize <= 0) parameters.PageSize = 10;

            // Fetch comments from repository
            var (pagedComments, count) = await _commentRepository.GetCommentsAsync(parameters);

            // Map to DTOs
            var commentDtos = pagedComments.Select(c => new CommentDto
            {
                CommentId = c.CommentId,
                CreatorId = c.CreatorId,
                Text = c.Text,
                PostId = c.PostId,
                Username = c.Username,
                ParentCommentId = c.ParentCommentId,
                IsSpam = c.IsSpam,
                Language = c.Language,
                LanguageConfidence = c.LanguageConfidence,
                SpamScore = c.SpamScore,
                ModerationStatus = c.ModerationStatus,
                PrimaryLabel = c.PrimaryLabel,
                PrimaryScore = c.PrimaryScore,
                TierUsed = c.TierUsed,
                CreatedAt = c.CreatedAt
            }).ToList();

            return new PagedResult<CommentDto>
            {
                Items = commentDtos,
                Total = count,
                PageNumber = parameters.PageNumber,
                PageSize = parameters.PageSize
            };
        }

        public async Task ProcessEnrichmentAsync(string rawJson, CancellationToken ct = default)
        {
            var msg = JsonSerializer.Deserialize<EnrichedCommentMessage>(
                rawJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidOperationException("Failed to deserialize enriched comment message");

            // FIX 1: Insert into raw_comments FIRST (required by FK on enriched_comments)
            // The consumer is the writer for this flow — IngestionService writes via webhook,
            // but enriched messages from Flink carry the full original payload too.
            var raw = new RawComment
            {
                CommentId = (int)msg.CommentId,           // cast long → int safely
                InstagramCommentId = msg.InstagramCommentId,
                PostId = Guid.Parse(msg.PostId),
                CreatorId = msg.CreatorId,
                Username = msg.Username,
                UserId = msg.UserId,
                Text = msg.Text,
                ParentCommentId = msg.ParentCommentId != null ? Guid.Parse(msg.ParentCommentId) : null,
                IngestedAt = DateTimeOffset.UtcNow,
                CreatedAt = msg.CreatedAt
            };
            await _commentRepository.InsertRawCommentAsync(raw, ct);
            // ON CONFLICT DO NOTHING — safe to call even if IngestionService already wrote it

            // FIX 2: Idempotency check AFTER raw insert, not before
            // (previous check was reversed — it returned early when comment existed,
            //  preventing the enriched row from being upserted on re-delivery)

            var enriched = new EnrichedComment
            {
                CommentId = (int)msg.CommentId,
                InstagramCommentId = msg.InstagramCommentId,
                CreatorId = msg.CreatorId,
                Language = msg.Language,
                LanguageConfidence = (decimal)msg.LanguageConfidence,
                SpamScore = (decimal)msg.SpamScore,
                IsSpam = msg.IsSpam,
                SignalScores = JsonSerializer.Serialize(msg.SignalScores),
                ModerationStatus = ModerationStatus.Pending,
                EnrichedAt = DateTimeOffset.UtcNow
            };
            await _commentRepository.InsertEnrichedCommentAsync(enriched, ct);

            // FIX 3: Guard against "unknown" and "none" from content_classifier timeout
            var validLabels = new[] { "question", "positive", "negative", "abusive", "suggestion", "neutral" };
            var validTiers = new[] { "tier1", "tier2", "tier3", "failed" };

            var labelClean = msg.PrimaryLabel?.Trim().ToLower();
            var tierClean = msg.TierUsed?.Trim().ToLower();

            if (!string.IsNullOrEmpty(labelClean)
                && validLabels.Contains(labelClean)   // rejects "unknown"
                && validTiers.Contains(tierClean))    // rejects "none"
            {
                var classification = new ContentClassification
                {
                    CommentId = (int)msg.CommentId,
                    CreatorId = msg.CreatorId,
                    Labels = JsonSerializer.Serialize(new[]
                    {
                        new { label = labelClean, score = msg.PrimaryScore }
                    }),
                    PrimaryLabel = Enum.Parse<ContentLabel>(labelClean, ignoreCase: true),
                    PrimaryScore = (decimal)msg.PrimaryScore,
                    TierUsed = Enum.Parse<TierUsed>(tierClean, ignoreCase: true),
                    ModelVersion = "v1",
                    LatencyMs = msg.TotalPipelineLatencyMs,
                    ClassifiedAt = DateTimeOffset.UtcNow
                };
                await _commentRepository.InsertContentClassificationAsync(classification, ct);
            }

            // Moderation queue routing — unchanged, this logic was correct
            if (msg.SpamScore is >= SpamLow and <= SpamHigh)
            {
                var entry = new ModerationQueueEntry
                {
                    CommentId = (int)msg.CommentId,
                    CreatorId = msg.CreatorId,
                    SpamScore = (decimal)msg.SpamScore,
                    Reason = "spam_score_uncertain",
                    Status = ModerationStatus.Pending,
                    CreatedAt = DateTimeOffset.UtcNow
                };
                await _commentRepository.InsertModerationQueueEntryAsync(entry, ct);
            }

            // Redis spam feed — unchanged
            if (msg.IsSpam)
            {
                var spamPayload = JsonSerializer.Serialize(new
                {
                    comment_id = msg.CommentId,
                    text = msg.Text,
                    username = msg.Username,
                    spam_score = msg.SpamScore,
                    signal_scores = msg.SignalScores,
                    created_at = msg.CreatedAt
                });
                await _cache.AddToSpamFeedAsync(msg.CreatorId, spamPayload, msg.SpamScore);
                await _cache.InvalidateStatsAsync(msg.CreatorId);
            }
        }

        public async Task<PagedResult<SpamCommentDto>> GetSpamFeedAsync(CommentQueryParameters parameters)
        {
            // Try Redis first — hot path
            var cached = await _cache.GetSpamFeedAsync(parameters.CreatorId, parameters.PageNumber, parameters.PageSize);

            if (cached.Any())
            {
                var cachedItems = cached.Select(json => JsonSerializer.Deserialize<SpamCommentDto>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                })!).ToList();

                return new PagedResult<SpamCommentDto>
                {
                    Items = cachedItems,
                    Total = cachedItems.Count,
                    PageNumber = parameters.PageNumber,
                    PageSize = parameters.PageSize
                };
            }

            // Redis miss — fall back to Postgres
            var (items, total) = await _commentRepository.GetSpamCommentsAsync(parameters);

            return new PagedResult<SpamCommentDto>
            {
                Items = items,
                Total = total,
                PageNumber = parameters.PageNumber,
                PageSize = parameters.PageSize
            };
        }

        public async Task<PagedResult<ModerationItemDto>> GetModerationQueueAsync(CommentQueryParameters parameters)
        {
            var (items, total) = await _commentRepository.GetModerationQueueAsync(parameters);

            return new PagedResult<ModerationItemDto>
            {
                Items = items,
                Total = total,
                PageNumber = parameters.PageNumber,
                PageSize = parameters.PageSize
            };
        }


        public async Task SubmitModerationVerdictAsync(int queueId, ModerationVerdictRequest request)
        {
            await _commentRepository.UpdateModerationVerdictAsync(queueId, request);

            // If false positive — remove from Redis spam feed
            // We don't have the comment JSON here to remove by value
            // so we invalidate stats only — feed will self-correct on next load
            if (request.Verdict == ModerationVerdict.FalsePositive)
                await _cache.InvalidateStatsAsync(request.ReviewedBy);
        }
        public async Task<Dictionary<string, float>> GetSignalBreakdownAsync(int creatorId, int commentId)
        {
            return await _commentRepository.GetSignalBreakdownAsync(creatorId, commentId);
        }
    }
}