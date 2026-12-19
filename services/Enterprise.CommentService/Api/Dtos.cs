namespace Enterprise.CommentService.Api;

/// <summary>A comment with its enrichment and moderation state (TARGET_SPEC §3 <c>CommentDto</c>).</summary>
public record CommentDto
{
    public required string CommentId { get; init; }
    public required string PostId { get; init; }
    public required string Username { get; init; }
    public required string Text { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public bool IsSpam { get; init; }
    public double SpamScore { get; init; }
    public required string Language { get; init; }
    public double LanguageConfidence { get; init; }
    public required string ContentLabel { get; init; }
    public double ContentConfidence { get; init; }
    public required string ContentTier { get; init; }
    public required string ModerationStatus { get; init; }

    /// <summary>True when any enrichment service was unavailable (see <see cref="CommentDetailDto.DegradedServices"/>).</summary>
    public bool Degraded { get; init; }
}

/// <summary><see cref="CommentDto"/> plus the spam-signal breakdown and degraded services (GET <c>/api/comments/{commentId}</c>).</summary>
public sealed record CommentDetailDto : CommentDto
{
    public required IReadOnlyDictionary<string, double> SignalScores { get; init; }
    public required IReadOnlyList<string> TriggeredSignals { get; init; }
    public required IReadOnlyList<string> DegradedServices { get; init; }

    /// <summary>The reviewer's note of the last decision, if any.</summary>
    public string? ModerationNote { get; init; }
}

/// <summary>A moderation queue entry with enough comment context to decide on it.</summary>
public sealed record ModerationItemDto
{
    public long QueueId { get; init; }
    public required string CommentId { get; init; }
    public required string PostId { get; init; }
    public required string Username { get; init; }
    public required string Text { get; init; }
    public DateTimeOffset CommentCreatedAt { get; init; }
    public double SpamScore { get; init; }
    public bool IsSpam { get; init; }
    public required string Reason { get; init; }
    public required string Status { get; init; }
    public int? ReviewedBy { get; init; }
    public DateTimeOffset? ReviewedAt { get; init; }
    public string? Note { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>Body of PATCH <c>/api/moderation/queue/{queueId}</c>. Validated by <see cref="RequestValidation.ValidateDecision"/>.</summary>
public sealed record ModerationDecisionRequest
{
    /// <summary><c>approve</c> or <c>reject</c> (case-sensitive).</summary>
    public string? Decision { get; init; }

    /// <summary>Optional reviewer note, at most 500 characters. Omitted keeps the existing note.</summary>
    public string? Note { get; init; }
}

/// <summary>GET <c>/api/analytics/overview</c> payload. Counts are 64-bit (PostgreSQL COUNT is bigint).</summary>
public sealed record AnalyticsOverviewDto
{
    public long TotalComments { get; init; }
    public long SpamComments { get; init; }

    /// <summary><see cref="SpamComments"/> / <see cref="TotalComments"/>, 0 when there are no comments.</summary>
    public double SpamRate { get; init; }

    public long PendingModeration { get; init; }
    public long Approved { get; init; }
    public long Rejected { get; init; }
    public required IReadOnlyList<LanguageCountDto> Languages { get; init; }
    public required IReadOnlyList<LabelCountDto> Labels { get; init; }
    public long DegradedCount { get; init; }
}

public sealed record LanguageCountDto(string Code, long Count);

public sealed record LabelCountDto(string Label, long Count);

/// <summary>One day of GET <c>/api/analytics/timeseries</c>; <c>Bucket</c> is the instant that day starts in the requested time zone.</summary>
public sealed record TimeseriesPointDto(DateTimeOffset Bucket, long Total, long Spam);
