using Enterprise.CommentService.Domain;
using Enterprise.CommentService.Tests.TestSupport;
using Xunit;

namespace Enterprise.CommentService.Tests.Unit;

/// <summary>D5 routing table (TARGET_SPEC §8), including degraded spam checks.</summary>
public sealed class ModerationRouterTests
{
    private const double Threshold = 0.40;

    [Theory]
    // degraded spam always goes to the queue, whatever the (neutral or not) spam fields say
    [InlineData(new[] { "spam" }, false, 0.0, ModerationRoute.ModerationQueue, QueueReasons.SpamCheckUnavailable)]
    [InlineData(new[] { "spam" }, true, 0.95, ModerationRoute.ModerationQueue, QueueReasons.SpamCheckUnavailable)]
    [InlineData(new[] { "spam", "content" }, false, 0.5, ModerationRoute.ModerationQueue, QueueReasons.SpamCheckUnavailable)]
    // other degraded services do not affect spam routing
    [InlineData(new[] { "language", "content" }, true, 0.9, ModerationRoute.SpamFeed, null)]
    [InlineData(new[] { "content" }, false, 0.1, ModerationRoute.None, null)]
    // is_spam → spam feed, regardless of score
    [InlineData(new string[0], true, 0.75, ModerationRoute.SpamFeed, null)]
    [InlineData(new string[0], true, 0.10, ModerationRoute.SpamFeed, null)]
    // score ≥ threshold (inclusive) → queue uncertain
    [InlineData(new string[0], false, 0.40, ModerationRoute.ModerationQueue, QueueReasons.SpamScoreUncertain)]
    [InlineData(new string[0], false, 0.69, ModerationRoute.ModerationQueue, QueueReasons.SpamScoreUncertain)]
    // below threshold → nothing
    [InlineData(new string[0], false, 0.3999, ModerationRoute.None, null)]
    [InlineData(new string[0], false, 0.0, ModerationRoute.None, null)]
    public void Routes_per_D5_table(string[] degraded, bool isSpam, double score, ModerationRoute expectedRoute, string? expectedReason)
    {
        var message = TestMessages.For(1001, "c1", isSpam, score, degraded);

        var decision = ModerationRouter.Route(message, Threshold);

        Assert.Equal(expectedRoute, decision.Route);
        Assert.Equal(expectedReason, decision.QueueReason);
    }

    [Fact]
    public void Threshold_comes_from_configuration()
    {
        var message = TestMessages.For(1001, "c1", isSpam: false, spamScore: 0.45);

        Assert.Equal(ModerationRoute.ModerationQueue, ModerationRouter.Route(message, 0.40).Route);
        Assert.Equal(ModerationRoute.None, ModerationRouter.Route(message, 0.50).Route);
    }

    [Fact]
    public void Degraded_fixture_routes_to_queue_with_spam_check_unavailable()
    {
        var decision = ModerationRouter.Route(TestMessages.Degraded(), Threshold);
        Assert.Equal(RoutingDecision.Queue(QueueReasons.SpamCheckUnavailable), decision);
    }
}
