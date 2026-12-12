using Enterprise.Shared.Contracts;

namespace Enterprise.CommentService.Tests.TestSupport;

/// <summary>Builds <see cref="EnrichedCommentV1"/> test messages from the golden fixtures in contracts/fixtures.</summary>
public static class TestMessages
{
    private static readonly string FixtureDir = Path.Combine(AppContext.BaseDirectory, "fixtures");

    public static string ValidJson => File.ReadAllText(Path.Combine(FixtureDir, "enriched.valid.json"));
    public static string DegradedJson => File.ReadAllText(Path.Combine(FixtureDir, "enriched.valid.degraded.json"));

    public static EnrichedCommentV1 Valid() => ContractJson.Deserialize<EnrichedCommentV1>(ValidJson);
    public static EnrichedCommentV1 Degraded() => ContractJson.Deserialize<EnrichedCommentV1>(DegradedJson);

    /// <summary>A valid message for a given tenant/comment with optional spam fields.</summary>
    public static EnrichedCommentV1 For(int creatorId, string commentId, bool isSpam = false, double spamScore = 0.1,
        IReadOnlyList<string>? degraded = null, DateTimeOffset? createdAt = null, DateTimeOffset? enrichedAt = null,
        string text = "nice photo", string language = "en", string label = "positive") => Valid() with
    {
        EventId = Guid.NewGuid(),
        CreatorId = creatorId,
        CommentId = commentId,
        IsSpam = isSpam,
        SpamScore = spamScore,
        DegradedServices = degraded ?? [],
        CreatedAt = createdAt ?? new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
        EnrichedAt = enrichedAt ?? new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero),
        Text = text,
        Language = language,
        ContentLabel = label,
    };
}
