namespace Enterprise.SpamFilterDetection.Models;

/// <summary>Validated input of one spam check (from <c>CheckCommentRequest</c>).</summary>
public sealed record CommentContext(string CommentId, string Comment, string Username, string UserId);

/// <summary>
/// Result of scoring one comment. <see cref="SignalScores"/> holds s_i of signals that ran; signals that failed are
/// listed in <see cref="FailedSignals"/> instead (they contributed 0 to <see cref="SpamScore"/>).
/// </summary>
public sealed record SpamResult(
    string CommentId,
    double SpamScore,
    bool IsSpam,
    IReadOnlyDictionary<string, double> SignalScores,
    IReadOnlyList<string> TriggeredSignals,
    IReadOnlyList<string> FailedSignals);

/// <summary>Every signal failed: no meaningful verdict exists. Mapped to gRPC UNAVAILABLE so Flink marks spam degraded.</summary>
public sealed class AllSignalsFailedException(IReadOnlyList<string> failedSignals)
    : Exception("All spam signals failed.")
{
    public IReadOnlyList<string> FailedSignals { get; } = failedSignals;
}
