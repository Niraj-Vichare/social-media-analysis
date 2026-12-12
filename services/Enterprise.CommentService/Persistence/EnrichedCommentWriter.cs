using Dapper;
using Npgsql;

namespace Enterprise.CommentService.Persistence;

/// <summary>Result of persisting one enriched message.</summary>
public enum PersistOutcome
{
    /// <summary>First time this comment was enriched.</summary>
    Inserted,

    /// <summary>A newer enrichment replaced an older one (moderation state untouched).</summary>
    Updated,

    /// <summary>The stored enrichment is the same or newer (redelivery/replay); nothing was changed.</summary>
    Stale,
}

/// <summary>Persists an enriched comment atomically. Test seam for the consumer handler.</summary>
public interface IEnrichedCommentWriter
{
    /// <summary>
    /// Writes raw, enriched, classification and (if routed) queue rows in one transaction.
    /// Throws <see cref="PermanentPersistenceException"/> for data that can never be stored; other exceptions may be transient.
    /// </summary>
    Task<PersistOutcome> PersistAsync(EnrichedCommentBatch batch, CancellationToken ct);
}

/// <summary>A message that can never be persisted (retrying cannot help). The consumer dead-letters it.</summary>
public sealed class PermanentPersistenceException(string message) : Exception(message);

/// <summary>
/// Dapper implementation of TARGET_SPEC §5 idempotency rules:
/// raw upsert (only newer <c>ingested_at</c>, never re-assigning the tenant), enriched upsert guarded by
/// <c>excluded.enriched_at &gt; existing</c>, classification upsert with the same guard, queue <c>ON CONFLICT DO NOTHING</c>.
/// Moderation columns (<c>moderation_status</c>, <c>moderated_by</c>, <c>moderated_at</c>) are never written here.
/// </summary>
public sealed class EnrichedCommentWriter(NpgsqlDataSource dataSource) : IEnrichedCommentWriter
{
    private const string UpsertRawSql = """
        INSERT INTO comments.raw_comments
            (comment_id, creator_id, post_id, user_id, username, text, parent_comment_id, source, created_at, ingested_at, event_id)
        VALUES
            (@CommentId, @CreatorId, @PostId, @UserId, @Username, @Text, @ParentCommentId, @Source, @CreatedAt, @IngestedAt, @EventId)
        ON CONFLICT (comment_id) DO UPDATE SET
            post_id = excluded.post_id,
            user_id = excluded.user_id,
            username = excluded.username,
            text = excluded.text,
            parent_comment_id = excluded.parent_comment_id,
            source = excluded.source,
            created_at = excluded.created_at,
            ingested_at = excluded.ingested_at,
            event_id = excluded.event_id
        WHERE comments.raw_comments.creator_id = excluded.creator_id
          AND excluded.ingested_at > comments.raw_comments.ingested_at;
        SELECT creator_id FROM comments.raw_comments WHERE comment_id = @CommentId;
        """;

    // RETURNING (xmax = 0) is true for a fresh insert, false for an update; no row means the guard rejected a stale message.
    private const string UpsertEnrichedSql = """
        INSERT INTO comments.enriched_comments
            (comment_id, creator_id, is_spam, spam_score, triggered_signals, signal_scores, language, language_confidence,
             degraded_services, processing_ms, enriched_at)
        VALUES
            (@CommentId, @CreatorId, @IsSpam, @SpamScore, @TriggeredSignals, CAST(@SignalScores AS jsonb), @Language, @LanguageConfidence,
             @DegradedServices, @ProcessingMs, @EnrichedAt)
        ON CONFLICT (comment_id) DO UPDATE SET
            is_spam = excluded.is_spam,
            spam_score = excluded.spam_score,
            triggered_signals = excluded.triggered_signals,
            signal_scores = excluded.signal_scores,
            language = excluded.language,
            language_confidence = excluded.language_confidence,
            degraded_services = excluded.degraded_services,
            processing_ms = excluded.processing_ms,
            enriched_at = excluded.enriched_at,
            updated_at = now()
        WHERE comments.enriched_comments.creator_id = excluded.creator_id
          AND excluded.enriched_at > comments.enriched_comments.enriched_at
        RETURNING (xmax = 0) AS inserted;
        """;

    private const string UpsertClassificationSql = """
        INSERT INTO comments.content_classifications (comment_id, creator_id, label, confidence, tier, classified_at)
        VALUES (@CommentId, @CreatorId, @Label, @Confidence, @Tier, @ClassifiedAt)
        ON CONFLICT (comment_id) DO UPDATE SET
            label = excluded.label,
            confidence = excluded.confidence,
            tier = excluded.tier,
            classified_at = excluded.classified_at
        WHERE comments.content_classifications.creator_id = excluded.creator_id
          AND excluded.classified_at > comments.content_classifications.classified_at;
        """;

    private const string InsertQueueSql = """
        INSERT INTO moderation.queue (comment_id, creator_id, spam_score, reason)
        VALUES (@CommentId, @CreatorId, @SpamScore, @Reason)
        ON CONFLICT (comment_id) DO NOTHING;
        """;

    public async Task<PersistOutcome> PersistAsync(EnrichedCommentBatch batch, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(batch);
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);

        var storedCreatorId = await connection.ExecuteScalarAsync<int>(Command(UpsertRawSql, batch.Raw, tx, ct));
        if (storedCreatorId != batch.Raw.CreatorId)
        {
            // A comment id already owned by another tenant: never re-assign it (would leak or corrupt tenant data).
            throw new PermanentPersistenceException("comment_id is already stored for a different creator.");
        }

        var inserted = await connection.QuerySingleOrDefaultAsync<bool?>(Command(UpsertEnrichedSql, batch.Enriched, tx, ct));
        if (inserted is null)
        {
            // Older or equal enrichment: keep the stored state; routing was already applied by the newer message.
            await tx.CommitAsync(ct);
            return PersistOutcome.Stale;
        }

        await connection.ExecuteAsync(Command(UpsertClassificationSql, batch.Classification, tx, ct));
        if (batch.Queue is not null)
            await connection.ExecuteAsync(Command(InsertQueueSql, batch.Queue, tx, ct));

        await tx.CommitAsync(ct);
        return inserted.Value ? PersistOutcome.Inserted : PersistOutcome.Updated;
    }

    private static CommandDefinition Command(string sql, object parameters, NpgsqlTransaction tx, CancellationToken ct) =>
        new(sql, parameters, tx, commandTimeout: SqlDefaults.CommandTimeoutSeconds, cancellationToken: ct);
}

/// <summary>Shared SQL execution settings.</summary>
public static class SqlDefaults
{
    /// <summary>Deadline for every SQL command (ENGINEERING_STANDARDS §6: deadlines on every remote call).</summary>
    public const int CommandTimeoutSeconds = 15;
}
