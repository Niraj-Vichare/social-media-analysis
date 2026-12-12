namespace Enterprise.CommentService.Domain;

/// <summary>
/// Moderation status vocabulary shared by <c>moderation.queue.status</c> and
/// <c>comments.enriched_comments.moderation_status</c> (V001 CHECK constraints).
/// </summary>
public static class ModerationStatuses
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";

    public static readonly IReadOnlyList<string> All = [Pending, Approved, Rejected];

    public static bool IsValid(string? value) => value is not null && All.Contains(value);
}

/// <summary>
/// Human decision vocabulary (TARGET_SPEC §8): <c>approve</c> = legitimate (<c>approved</c>);
/// <c>reject</c> = spam/hidden (<c>rejected</c>).
/// </summary>
public static class ModerationDecisions
{
    public const string Approve = "approve";
    public const string Reject = "reject";
    public const int MaxNoteLength = 500;

    /// <summary>Maps a decision to the status it produces; returns null for anything outside the allow-list (case-sensitive).</summary>
    public static string? ToStatus(string? decision) => decision switch
    {
        Approve => ModerationStatuses.Approved,
        Reject => ModerationStatuses.Rejected,
        _ => null,
    };
}

/// <summary>The state a moderation decision should leave the queue row in, or <see cref="IsNoOp"/> if nothing changes.</summary>
public readonly record struct DecisionOutcome(bool IsNoOp, string Status, string? Note);

/// <summary>
/// Decides whether a moderation PATCH changes anything (TARGET_SPEC §3: re-sending the same decision is idempotent;
/// changing an existing decision is allowed and recorded).
/// A missing note keeps the existing note. The request is a no-op only when both the status and the resulting note are unchanged,
/// in which case <c>reviewed_by</c>/<c>reviewed_at</c> are not rewritten.
/// </summary>
public static class ModerationDecisionPolicy
{
    public static DecisionOutcome Evaluate(string currentStatus, string? currentNote, string newStatus, string? newNote)
    {
        var resultingNote = newNote ?? currentNote;
        var noOp = string.Equals(currentStatus, newStatus, StringComparison.Ordinal)
                   && string.Equals(currentNote, resultingNote, StringComparison.Ordinal);
        return new DecisionOutcome(noOp, newStatus, resultingNote);
    }
}
