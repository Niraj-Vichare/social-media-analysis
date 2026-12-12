using Enterprise.SpamFilterDetection.Models;
using Enterprise.SpamFilterDetection.Redis;

namespace Enterprise.SpamFilterDetection.Signals;

/// <summary>
/// Burst detection: how many comments the same <c>user_id</c> posted in the last <see cref="Window"/>.
/// ≤3 → 0, 4–5 → 0.3, 6–10 → 0.7, &gt;10 → 1. No baseline score for normal users (the old 0.1 floor inflated every
/// noisy-OR score). Throws if Redis is unavailable (the scorer isolates it).
/// </summary>
public sealed class VelocitySignal(ISpamSignalStore store, TimeProvider time) : ISpamSignal
{
    public const string SignalName = "VelocitySignal";
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(60);

    public string Name => SignalName;

    public async Task<double> EvaluateAsync(CommentContext context, CancellationToken ct)
    {
        var count = await store.RecordVelocityAsync(context.UserId, context.CommentId, time.GetUtcNow(), Window);
        return ScoreForCount(count);
    }

    /// <summary>Maps a per-window comment count to s_i.</summary>
    public static double ScoreForCount(long count) => count switch
    {
        <= 3 => 0.0,
        <= 5 => 0.3,
        <= 10 => 0.7,
        _ => 1.0,
    };
}
