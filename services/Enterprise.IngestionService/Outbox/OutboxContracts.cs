namespace Enterprise.IngestionService.Outbox;

/// <summary>A pending <c>ingestion.outbox</c> row. <see cref="Attempts"/> counts earlier failed deliveries.</summary>
public sealed record OutboxMessage(long OutboxId, string Topic, string Key, string Payload, int Attempts);

/// <summary>Claims due outbox rows so that concurrent publishers never deliver the same row at the same time.</summary>
public interface IOutboxRepository
{
    /// <summary>
    /// Opens a transaction and locks up to <paramref name="maxRows"/> unpublished rows whose <c>next_attempt_at</c> is
    /// due (<c>FOR UPDATE SKIP LOCKED</c>). The locks are held until the batch is committed or disposed.
    /// </summary>
    Task<IOutboxBatch> ClaimBatchAsync(int maxRows, CancellationToken ct);
}

/// <summary>A claimed batch. Disposing without <see cref="CommitAsync"/> rolls back (rows become claimable again).</summary>
public interface IOutboxBatch : IAsyncDisposable
{
    IReadOnlyList<OutboxMessage> Messages { get; }

    /// <summary>Sets <c>published_at</c> and clears <c>last_error</c>.</summary>
    Task MarkPublishedAsync(long outboxId, CancellationToken ct);

    /// <summary>Increments <c>attempts</c>, stores the (already sanitized) error and schedules the next attempt.</summary>
    Task MarkFailedAsync(long outboxId, string error, DateTimeOffset nextAttemptAt, CancellationToken ct);

    Task CommitAsync(CancellationToken ct);
}

/// <summary>Delivers one outbox payload to its topic. Completes only after the broker acknowledged (acks=all).</summary>
public interface IOutboxSender
{
    Task SendAsync(OutboxMessage message, CancellationToken ct);
}
