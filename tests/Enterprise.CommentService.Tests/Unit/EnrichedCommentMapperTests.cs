using System.Text.Json;
using Enterprise.CommentService.Domain;
using Enterprise.CommentService.Persistence;
using Enterprise.CommentService.Tests.TestSupport;
using Xunit;

namespace Enterprise.CommentService.Tests.Unit;

/// <summary>EnrichedCommentV1 → row parameters (X-01 consumer side: string ids, UTC times, column scale).</summary>
public sealed class EnrichedCommentMapperTests
{
    [Fact]
    public void Maps_valid_fixture_with_ids_as_strings_and_utc_times()
    {
        var m = TestMessages.Valid();

        var batch = EnrichedCommentMapper.Map(m, RoutingDecision.None);

        Assert.Equal("17841400455970147", batch.Raw.CommentId);
        Assert.Equal("17846368219941196", batch.Raw.PostId);
        Assert.Equal("10293847561", batch.Raw.UserId);
        Assert.Equal(1001, batch.Raw.CreatorId);
        Assert.Null(batch.Raw.ParentCommentId);
        Assert.Equal("csv", batch.Raw.Source);
        Assert.Equal(m.EventId, batch.Raw.EventId);
        Assert.Equal(DateTimeKind.Utc, batch.Raw.CreatedAt.Kind);
        Assert.Equal(new DateTime(2024, 1, 15, 8, 23, 11, DateTimeKind.Utc), batch.Raw.CreatedAt);
        Assert.Equal(DateTimeKind.Utc, batch.Enriched.EnrichedAt.Kind);
        Assert.Equal(m.Text, batch.Raw.Text);

        Assert.Equal(0.12m, batch.Enriched.SpamScore);
        Assert.Equal(0.99m, batch.Enriched.LanguageConfidence);
        Assert.Equal(123.4m, batch.Enriched.ProcessingMs);
        Assert.Equal("en", batch.Enriched.Language);
        Assert.Empty(batch.Enriched.DegradedServices);

        var scores = JsonSerializer.Deserialize<Dictionary<string, double>>(batch.Enriched.SignalScores);
        Assert.NotNull(scores);
        Assert.Equal(0.2, scores["VelocitySignal"]);

        Assert.Equal("question", batch.Classification.Label);
        Assert.Equal("tier1", batch.Classification.Tier);
        Assert.Equal(0.91m, batch.Classification.Confidence);
        Assert.Equal(batch.Enriched.EnrichedAt, batch.Classification.ClassifiedAt);
        Assert.Null(batch.Queue);
    }

    [Fact]
    public void Queue_row_is_created_only_for_the_queue_route()
    {
        var m = TestMessages.Degraded();

        var queued = EnrichedCommentMapper.Map(m, RoutingDecision.Queue(QueueReasons.SpamCheckUnavailable));
        var spam = EnrichedCommentMapper.Map(m, RoutingDecision.SpamFeed);

        Assert.NotNull(queued.Queue);
        Assert.Equal(QueueReasons.SpamCheckUnavailable, queued.Queue.Reason);
        Assert.Equal(m.CommentId, queued.Queue.CommentId);
        Assert.Equal(m.CreatorId, queued.Queue.CreatorId);
        Assert.Equal(new[] { "spam", "content" }, queued.Enriched.DegradedServices);
        Assert.Null(spam.Queue);
    }

    [Fact]
    public void Scores_are_rounded_to_column_scale()
    {
        var m = TestMessages.For(1001, "c1", spamScore: 0.123456789) with { ProcessingMs = 1.23456 };

        var batch = EnrichedCommentMapper.Map(m, RoutingDecision.None);

        Assert.Equal(0.1235m, batch.Enriched.SpamScore);
        Assert.Equal(1.23m, batch.Enriched.ProcessingMs);
    }

    [Fact]
    public void Enriched_row_has_no_moderation_columns()
    {
        // The pipeline must never write moderation_status / moderated_by / moderated_at (TARGET_SPEC §5).
        var names = typeof(EnrichedCommentRow).GetProperties().Select(p => p.Name).ToList();
        Assert.DoesNotContain(names, n => n.StartsWith("Moderat", StringComparison.Ordinal));
    }
}
