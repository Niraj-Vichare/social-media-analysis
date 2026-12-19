using System.Text.Json;
using Enterprise.CommentService.Api;

namespace Enterprise.CommentService.Persistence;

// Dapper materialisation targets. Column aliases in SQL match these property names exactly (no global
// MatchNamesWithUnderscores state). timestamptz is read as UTC DateTime (Npgsql default) and converted at the edge.

/// <summary>One row of the comment list / spam feed query.</summary>
public class CommentRow
{
    public string CommentId { get; set; } = string.Empty;
    public string PostId { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public bool IsSpam { get; set; }
    public decimal SpamScore { get; set; }
    public string Language { get; set; } = string.Empty;
    public decimal LanguageConfidence { get; set; }
    public string ContentLabel { get; set; } = string.Empty;
    public decimal ContentConfidence { get; set; }
    public string ContentTier { get; set; } = string.Empty;
    public string ModerationStatus { get; set; } = string.Empty;
    public string[] DegradedServices { get; set; } = [];

    public CommentDto ToDto() => new()
    {
        CommentId = CommentId,
        PostId = PostId,
        Username = Username,
        Text = Text,
        CreatedAt = RowTime.ToUtc(CreatedAt),
        IsSpam = IsSpam,
        SpamScore = (double)SpamScore,
        Language = Language,
        LanguageConfidence = (double)LanguageConfidence,
        ContentLabel = ContentLabel,
        ContentConfidence = (double)ContentConfidence,
        ContentTier = ContentTier,
        ModerationStatus = ModerationStatus,
        Degraded = DegradedServices.Length > 0,
    };
}

/// <summary>Comment row plus the signal breakdown (GET /api/comments/{commentId}).</summary>
public sealed class CommentDetailRow : CommentRow
{
    public string[] TriggeredSignals { get; set; } = [];

    public string? ModerationNote { get; set; }

    /// <summary>jsonb rendered as text by the query.</summary>
    public string SignalScores { get; set; } = "{}";

    public CommentDetailDto ToDetailDto()
    {
        var b = ToDto();
        return new CommentDetailDto
        {
            CommentId = b.CommentId,
            PostId = b.PostId,
            Username = b.Username,
            Text = b.Text,
            CreatedAt = b.CreatedAt,
            IsSpam = b.IsSpam,
            SpamScore = b.SpamScore,
            Language = b.Language,
            LanguageConfidence = b.LanguageConfidence,
            ContentLabel = b.ContentLabel,
            ContentConfidence = b.ContentConfidence,
            ContentTier = b.ContentTier,
            ModerationStatus = b.ModerationStatus,
            Degraded = b.Degraded,
            SignalScores = JsonSerializer.Deserialize<Dictionary<string, double>>(SignalScores) ?? [],
            TriggeredSignals = TriggeredSignals,
            DegradedServices = DegradedServices,
            ModerationNote = ModerationNote,
        };
    }
}

/// <summary>One moderation queue row joined with its comment.</summary>
public sealed class ModerationRow
{
    public long QueueId { get; set; }
    public string CommentId { get; set; } = string.Empty;
    public string PostId { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public DateTime CommentCreatedAt { get; set; }
    public decimal SpamScore { get; set; }
    public bool IsSpam { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }

    public ModerationItemDto ToDto() => new()
    {
        QueueId = QueueId,
        CommentId = CommentId,
        PostId = PostId,
        Username = Username,
        Text = Text,
        CommentCreatedAt = RowTime.ToUtc(CommentCreatedAt),
        SpamScore = (double)SpamScore,
        IsSpam = IsSpam,
        Reason = Reason,
        Status = Status,
        ReviewedBy = ReviewedBy,
        ReviewedAt = ReviewedAt is { } r ? RowTime.ToUtc(r) : null,
        Note = Note,
        CreatedAt = RowTime.ToUtc(CreatedAt),
    };
}

/// <summary>Aggregate counts for the analytics overview.</summary>
public sealed class OverviewCountsRow
{
    public long TotalComments { get; set; }
    public long SpamComments { get; set; }
    public long Approved { get; set; }
    public long Rejected { get; set; }
    public long DegradedCount { get; set; }
}

/// <summary>One timeseries bucket.</summary>
public sealed class TimeseriesRow
{
    public DateTime Bucket { get; set; }
    public long Total { get; set; }
    public long Spam { get; set; }
}

/// <summary>Converts Npgsql timestamptz values (UTC DateTime) to <see cref="DateTimeOffset"/> with a zero offset.</summary>
public static class RowTime
{
    public static DateTimeOffset ToUtc(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc), TimeSpan.Zero);
}
