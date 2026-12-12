using Enterprise.IngestionService.Configuration;
using Enterprise.IngestionService.Creators;
using Enterprise.IngestionService.Persistence;
using Microsoft.Extensions.Options;

namespace Enterprise.IngestionService.Webhooks;

/// <summary>Counts for one webhook delivery (returned to Meta in the 200 body; useful in logs and tests).</summary>
public sealed record WebhookProcessingSummary(int Accepted, int Duplicates, int Dropped, int Ignored);

/// <summary>
/// Turns a verified Meta webhook into durable outbox rows. For every <c>comments</c> change: normalize → resolve the
/// creator that owns <c>entry.id</c> → build <c>RawCommentV1</c> → enqueue transactionally (dedupe + outbox).
/// Permanently bad changes and unknown creators are dropped with a structured log (no comment text or usernames).
/// Throws <see cref="CreatorServiceUnavailableException"/> or database exceptions so the caller answers 5xx and Meta
/// retries the whole delivery; already-committed comments are then deduplicated.
/// </summary>
public sealed class WebhookProcessor(
    ICreatorValidator creators,
    IIngestionStore store,
    IOptions<KafkaOptions> kafka,
    TimeProvider time,
    ILogger<WebhookProcessor> logger)
{
    public const string CommentsField = "comments";

    public async Task<WebhookProcessingSummary> ProcessAsync(MetaWebhookPayload payload, CancellationToken ct)
    {
        int accepted = 0, duplicates = 0, dropped = 0, ignored = 0;
        var creatorCache = new Dictionary<string, CreatorValidation>(StringComparer.Ordinal);
        var topic = kafka.Value.RawTopic;

        foreach (var entry in payload.Entry ?? [])
        {
            foreach (var change in entry.Changes ?? [])
            {
                if (!string.Equals(change.Field, CommentsField, StringComparison.Ordinal))
                {
                    ignored++;
                    continue;
                }

                var now = time.GetUtcNow();
                var normalized = InstagramCommentNormalizer.Normalize(entry, change.Value, now);
                if (normalized.Comment is not { } comment)
                {
                    dropped++;
                    logger.LogWarning("Dropped webhook comment change: {DropReason}", normalized.DropReason);
                    continue;
                }

                using var scope = logger.BeginScope(new Dictionary<string, object> { ["comment_id"] = comment.CommentId });

                if (!creatorCache.TryGetValue(comment.CreatorInstagramId, out var creator))
                {
                    creator = await creators.ValidateAsync(comment.CreatorInstagramId, ct);
                    creatorCache[comment.CreatorInstagramId] = creator;
                }

                if (!creator.IsValid)
                {
                    dropped++;
                    logger.LogWarning("Dropped webhook comment: {DropReason}", "unknown_or_inactive_creator");
                    continue;
                }

                var message = comment.ToRawComment(creator.CreatorId, Guid.NewGuid(), now);
                var errors = message.Validate();
                if (errors.Count > 0)
                {
                    // Contract errors name fields only, never values.
                    dropped++;
                    logger.LogWarning("Dropped webhook comment: {DropReason} ({ContractErrors})", "contract_violation", string.Join("; ", errors));
                    continue;
                }

                if (await store.TryEnqueueAsync(message, topic, ct))
                {
                    accepted++;
                    logger.LogInformation("Webhook comment queued for {Topic} with event_id {EventId} for creator {CreatorId}",
                        topic, message.EventId, message.CreatorId);
                }
                else
                {
                    duplicates++;
                    logger.LogInformation("Duplicate webhook comment ignored");
                }
            }
        }

        return new WebhookProcessingSummary(accepted, duplicates, dropped, ignored);
    }
}
