namespace Enterprise.CommentService.Messaging;

/// <summary>
/// Retry schedule for transient persistence failures (TARGET_SPEC §6): up to <see cref="MaxRetries"/> retries after the first
/// attempt, delay = 200 ms × 2^(retry−1), with ±20 % uniform jitter.
/// </summary>
public sealed class RetryBackoff(Func<double> nextUnitRandom)
{
    public const int MaxRetries = 3;
    public const int MaxAttempts = MaxRetries + 1;
    public static readonly TimeSpan BaseDelay = TimeSpan.FromMilliseconds(200);
    public const double JitterFraction = 0.20;

    /// <summary>Production instance using <see cref="Random.Shared"/>.</summary>
    public static RetryBackoff Default { get; } = new(Random.Shared.NextDouble);

    /// <summary>Delay before retry number <paramref name="retry"/> (1-based).</summary>
    public TimeSpan DelayFor(int retry)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(retry, 1);
        var nominal = BaseDelay.TotalMilliseconds * Math.Pow(2, retry - 1);
        var jitter = 1 + JitterFraction * (2 * nextUnitRandom() - 1); // uniform in [0.8, 1.2)
        return TimeSpan.FromMilliseconds(nominal * jitter);
    }
}
