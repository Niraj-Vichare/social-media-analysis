using Enterprise.SpamFilterDetection.Configuration;
using Enterprise.SpamFilterDetection.Models;
using Enterprise.SpamFilterDetection.Signals;
using Microsoft.Extensions.Options;

namespace Enterprise.SpamFilterDetection.Scoring;

/// <summary>Scores a comment from all registered <see cref="ISpamSignal"/>s.</summary>
public interface ISpamScorer
{
    /// <summary>
    /// Runs every signal concurrently with fault isolation. Throws <see cref="AllSignalsFailedException"/> when no
    /// signal produced a score, and <see cref="OperationCanceledException"/> when <paramref name="ct"/> is cancelled.
    /// </summary>
    Task<SpamResult> ScoreAsync(CommentContext context, CancellationToken ct);
}

/// <summary>D5 noisy-OR combination (TARGET_SPEC §8): <c>score = 1 − Π(1 − cap_i · s_i)</c>.</summary>
public static class NoisyOr
{
    /// <summary>Combines (cap, s) pairs. Inputs are clamped to [0,1]; the result is in [0,1].</summary>
    public static double Combine(IEnumerable<(double Cap, double Score)> contributions)
    {
        var notSpam = 1.0;
        foreach (var (cap, score) in contributions)
            notSpam *= 1 - Math.Clamp(cap, 0, 1) * Math.Clamp(score, 0, 1);
        return Math.Clamp(1 - notSpam, 0, 1);
    }
}

/// <summary>
/// Default <see cref="ISpamScorer"/>. A signal that throws, times out (<c>SpamScoring:SignalTimeoutMs</c>) or returns
/// NaN is isolated (audit BE-S-32): it contributes 0, is logged, and is reported in <see cref="SpamResult.FailedSignals"/>.
/// Replaces the weighted-average scorer (audit BE-S-29).
/// </summary>
public sealed class NoisyOrSpamScorer(
    IEnumerable<ISpamSignal> signals,
    IOptions<SpamScoringOptions> options,
    ILogger<NoisyOrSpamScorer> logger) : ISpamScorer
{
    private readonly IReadOnlyList<ISpamSignal> _signals = signals.ToList();
    private readonly SpamScoringOptions _options = options.Value;

    public async Task<SpamResult> ScoreAsync(CommentContext context, CancellationToken ct)
    {
        var timeout = TimeSpan.FromMilliseconds(_options.SignalTimeoutMs);
        var outcomes = await Task.WhenAll(_signals.Select(s => EvaluateIsolatedAsync(s, context, timeout, ct)));
        ct.ThrowIfCancellationRequested();

        var scores = new Dictionary<string, double>(StringComparer.Ordinal);
        var failed = new List<string>();
        foreach (var (name, score) in outcomes)
        {
            if (score is { } s) scores[name] = s;
            else failed.Add(name);
        }

        if (scores.Count == 0)
            throw new AllSignalsFailedException(failed);

        var total = NoisyOr.Combine(scores.Select(kv => (_options.CapFor(kv.Key), kv.Value)));
        var triggered = scores.Where(kv => kv.Value >= _options.SignalTriggerThreshold).Select(kv => kv.Key).ToList();

        return new SpamResult(context.CommentId, total, total >= _options.SpamThreshold, scores, triggered, failed);
    }

    private async Task<(string Name, double? Score)> EvaluateIsolatedAsync(
        ISpamSignal signal, CommentContext context, TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            var score = await signal.EvaluateAsync(context, ct).WaitAsync(timeout, ct);
            if (double.IsNaN(score))
            {
                logger.LogWarning("Spam signal {Signal} returned NaN for comment {CommentId}; ignored", signal.Name, context.CommentId);
                return (signal.Name, null);
            }
            return (signal.Name, Math.Clamp(score, 0, 1));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Defined outcome: this signal contributes 0 and is reported as failed; the others still decide.
            logger.LogWarning("Spam signal {Signal} failed for comment {CommentId} ({ErrorType}); contributing 0",
                signal.Name, context.CommentId, ex.GetType().Name);
            return (signal.Name, null);
        }
    }
}
