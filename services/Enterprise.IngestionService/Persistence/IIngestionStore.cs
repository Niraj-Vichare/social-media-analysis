using Enterprise.Shared.Contracts;

namespace Enterprise.IngestionService.Persistence;

/// <summary>
/// Durable hand-off of an accepted webhook comment (transactional outbox, ADR-0005 / audit X-15, BE-S-08).
/// </summary>
public interface IIngestionStore
{
    /// <summary>
    /// In ONE transaction: records <c>comment_id</c> in <c>ingestion.received_comments</c> and, only if it was not seen
    /// before, inserts an <c>ingestion.outbox</c> row with the serialized <paramref name="message"/> for
    /// <paramref name="topic"/> (key = comment_id). Returns false for a duplicate (nothing written).
    /// Throws on database failure; nothing is committed in that case.
    /// </summary>
    Task<bool> TryEnqueueAsync(RawCommentV1 message, string topic, CancellationToken ct);
}
