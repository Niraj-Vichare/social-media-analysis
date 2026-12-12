using Enterprise.SpamFilterDetection.Models;

namespace Enterprise.SpamFilterDetection.Signals;

/// <summary>
/// One spam heuristic (Strategy). Returns s_i ∈ [0,1]; 0 = no evidence. Implementations may throw on dependency
/// failure — the scorer isolates them. <see cref="Name"/> is the key in <c>signal_scores</c> and <c>SpamScoring:Caps</c>.
/// </summary>
public interface ISpamSignal
{
    string Name { get; }
    Task<double> EvaluateAsync(CommentContext context, CancellationToken ct);
}
