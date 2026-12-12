using Enterprise.Shared.Contracts;

namespace Enterprise.FakeMetaProducer;

/// <summary>Implements <see cref="ProducerOptions.RebaseTimestamps"/>.</summary>
public static class TimestampRebaser
{
    /// <summary>
    /// Shift every <c>created_at</c> by the same offset so the newest equals <paramref name="now"/> (UTC).
    /// Relative spacing and order are preserved (velocity bursts stay bursts). An empty list is returned unchanged.
    /// </summary>
    public static IReadOnlyList<RawCommentV1> Rebase(IReadOnlyList<RawCommentV1> messages, DateTimeOffset now)
    {
        if (messages.Count == 0) return messages;
        var shift = now.ToUniversalTime() - messages.Max(m => m.CreatedAt);
        return messages.Select(m => m with { CreatedAt = (m.CreatedAt + shift).ToUniversalTime() }).ToList();
    }
}
