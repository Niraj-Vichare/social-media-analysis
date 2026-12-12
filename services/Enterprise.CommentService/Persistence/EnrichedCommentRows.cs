using System.Text.Json;
using Enterprise.CommentService.Domain;
using Enterprise.Shared.Contracts;

namespace Enterprise.CommentService.Persistence;

/// <summary>Parameters for the <c>comments.raw_comments</c> upsert. Timestamps are UTC <see cref="DateTime"/> (Npgsql timestamptz).</summary>
public sealed record RawCommentRow(
    string CommentId, int CreatorId, string PostId, string UserId, string Username, string Text,
    string? ParentCommentId, string Source, DateTime CreatedAt, DateTime IngestedAt, Guid EventId);

/// <summary>Parameters for the <c>comments.enriched_comments</c> upsert. Contains no moderation columns: the pipeline never writes them.</summary>
public sealed record EnrichedCommentRow(
    string CommentId, int CreatorId, bool IsSpam, decimal SpamScore, string[] TriggeredSignals, string SignalScores,
    string Language, decimal LanguageConfidence, string[] DegradedServices, decimal ProcessingMs, DateTime EnrichedAt);

/// <summary>Parameters for the <c>comments.content_classifications</c> upsert.</summary>
public sealed record ClassificationRow(string CommentId, int CreatorId, string Label, decimal Confidence, string Tier, DateTime ClassifiedAt);

/// <summary>Parameters for the <c>moderation.queue</c> insert-if-absent.</summary>
public sealed record QueueRow(string CommentId, int CreatorId, decimal SpamScore, string Reason);

/// <summary>Everything one enriched message writes, in one transaction. <see cref="Queue"/> is null when routing creates no queue entry.</summary>
public sealed record EnrichedCommentBatch(
    RawCommentRow Raw, EnrichedCommentRow Enriched, ClassificationRow Classification, QueueRow? Queue, RoutingDecision Routing);

/// <summary>
/// Maps a validated <see cref="EnrichedCommentV1"/> plus its routing decision to row parameters.
/// Scores are rounded to the column scale (numeric(5,4), numeric(10,2)) so redeliveries write identical values.
/// </summary>
public static class EnrichedCommentMapper
{
    private const int ScoreScale = 4;
    private const int ProcessingMsScale = 2;

    public static EnrichedCommentBatch Map(EnrichedCommentV1 m, RoutingDecision routing)
    {
        ArgumentNullException.ThrowIfNull(m);
        var spamScore = Score(m.SpamScore);

        var raw = new RawCommentRow(
            m.CommentId, m.CreatorId, m.PostId, m.UserId, m.Username, m.Text, m.ParentCommentId, m.Source,
            m.CreatedAt.UtcDateTime, m.IngestedAt.UtcDateTime, m.EventId);

        var enriched = new EnrichedCommentRow(
            m.CommentId, m.CreatorId, m.IsSpam, spamScore,
            m.TriggeredSignals.ToArray(),
            JsonSerializer.Serialize(m.SignalScores, ContractJson.Options),
            m.Language, Score(m.LanguageConfidence),
            m.DegradedServices.ToArray(),
            Math.Round((decimal)m.ProcessingMs, ProcessingMsScale, MidpointRounding.AwayFromZero),
            m.EnrichedAt.UtcDateTime);

        var classification = new ClassificationRow(
            m.CommentId, m.CreatorId, m.ContentLabel, Score(m.ContentConfidence), m.ContentTier, m.EnrichedAt.UtcDateTime);

        var queue = routing.Route == ModerationRoute.ModerationQueue
            ? new QueueRow(m.CommentId, m.CreatorId, spamScore,
                routing.QueueReason ?? throw new InvalidOperationException("Queue route requires a reason."))
            : null;

        return new EnrichedCommentBatch(raw, enriched, classification, queue, routing);
    }

    private static decimal Score(double value) => Math.Round((decimal)value, ScoreScale, MidpointRounding.AwayFromZero);
}
