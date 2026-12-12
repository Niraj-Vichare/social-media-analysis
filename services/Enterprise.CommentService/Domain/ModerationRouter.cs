using Enterprise.Shared.Contracts;

namespace Enterprise.CommentService.Domain;

/// <summary>Where an enriched comment goes after persistence. Exactly one route per comment (TARGET_SPEC §8).</summary>
public enum ModerationRoute
{
    /// <summary>Stored only; no queue entry.</summary>
    None,

    /// <summary>Shown in the spam feed (<c>is_spam = true</c>); status stays <c>pending</c> until a human acts.</summary>
    SpamFeed,

    /// <summary>A <c>moderation.queue</c> row is created with <see cref="RoutingDecision.QueueReason"/>.</summary>
    ModerationQueue,
}

/// <summary>Outcome of <see cref="ModerationRouter.Route"/>. <see cref="QueueReason"/> is set only for <see cref="ModerationRoute.ModerationQueue"/>.</summary>
public readonly record struct RoutingDecision(ModerationRoute Route, string? QueueReason)
{
    public static readonly RoutingDecision None = new(ModerationRoute.None, null);
    public static readonly RoutingDecision SpamFeed = new(ModerationRoute.SpamFeed, null);
    public static RoutingDecision Queue(string reason) => new(ModerationRoute.ModerationQueue, reason);
}

/// <summary>
/// D5 routing (TARGET_SPEC §8), evaluated in order:
/// 1. spam check degraded → queue (<see cref="QueueReasons.SpamCheckUnavailable"/>) — a degraded result is never trusted as "not spam";
/// 2. <c>is_spam</c> → spam feed;
/// 3. <c>spam_score ≥ reviewThreshold</c> → queue (<see cref="QueueReasons.SpamScoreUncertain"/>);
/// 4. otherwise no route.
/// </summary>
public static class ModerationRouter
{
    public static RoutingDecision Route(EnrichedCommentV1 message, double reviewThreshold)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.SpamCheckDegraded) return RoutingDecision.Queue(QueueReasons.SpamCheckUnavailable);
        if (message.IsSpam) return RoutingDecision.SpamFeed;
        if (message.SpamScore >= reviewThreshold) return RoutingDecision.Queue(QueueReasons.SpamScoreUncertain);
        return RoutingDecision.None;
    }
}

/// <summary>Values written to <c>moderation.queue.reason</c>.</summary>
public static class QueueReasons
{
    public const string SpamCheckUnavailable = "spam_check_unavailable";
    public const string SpamScoreUncertain = "spam_score_uncertain";
}
