using Confluent.Kafka;
using Enterprise.IngestionService.Configuration;
using Microsoft.Extensions.Options;

namespace Enterprise.IngestionService.Outbox;

/// <summary>
/// One publishing pass over the outbox: claim a batch, send every row, mark each row published or failed (with
/// exponential backoff), commit. A failed row never blocks the others; rows are never dropped.
/// Duplicates are possible if the process dies between broker ack and commit — consumers are idempotent (ADR-0005).
/// </summary>
public sealed class OutboxDispatcher(
    IOutboxRepository repository,
    IOutboxSender sender,
    IOptions<OutboxOptions> options,
    TimeProvider time,
    ILogger<OutboxDispatcher> logger)
{
    /// <summary>Upper bound for <c>ingestion.outbox.last_error</c>.</summary>
    public const int MaxErrorLength = 500;

    private readonly OutboxOptions _options = options.Value;

    /// <summary>Runs one pass. Returns the number of rows claimed (0 = nothing due).</summary>
    public async Task<int> DispatchOnceAsync(CancellationToken ct)
    {
        await using var batch = await repository.ClaimBatchAsync(_options.BatchSize, ct);
        if (batch.Messages.Count == 0)
            return 0;

        // Once rows are claimed, finish the pass even during shutdown: sends are bounded by the producer's message
        // timeout, and abandoning acknowledged sends would only cause duplicate publishes on the next start.
        var sends = batch.Messages.Select(m => (Message: m, Task: sender.SendAsync(m, CancellationToken.None))).ToList();

        var published = 0;
        foreach (var (message, send) in sends)
        {
            try
            {
                await send;
                await batch.MarkPublishedAsync(message.OutboxId, CancellationToken.None);
                published++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var attempts = message.Attempts + 1;
                var next = time.GetUtcNow() + OutboxBackoff.Compute(attempts,
                    TimeSpan.FromMilliseconds(_options.BaseBackoffMs), TimeSpan.FromMilliseconds(_options.MaxBackoffMs),
                    Random.Shared.NextDouble());
                await batch.MarkFailedAsync(message.OutboxId, DescribeError(ex), next, CancellationToken.None);

                var level = attempts >= _options.AlertAfterAttempts ? LogLevel.Error : LogLevel.Warning;
                logger.Log(level, "Outbox row {OutboxId} (key {MessageKey}) delivery failed (attempt {Attempts}): {Error}; next attempt at {NextAttemptAt:o}",
                    message.OutboxId, message.Key, attempts, DescribeError(ex), next);
            }
        }

        await batch.CommitAsync(CancellationToken.None);
        if (published > 0)
            logger.LogInformation("Outbox published {Published}/{Claimed} rows", published, sends.Count);
        return sends.Count;
    }

    /// <summary>
    /// Error text safe to persist and log: exception type plus broker error code/reason. Never the exception message
    /// of arbitrary exceptions (could echo payload/PII). Truncated to <see cref="MaxErrorLength"/>.
    /// </summary>
    public static string DescribeError(Exception ex)
    {
        var text = ex switch
        {
            KafkaException ke => $"{ex.GetType().Name}: {ke.Error.Code}: {ke.Error.Reason}",
            _ => ex.GetType().Name,
        };
        return text.Length > MaxErrorLength ? text[..MaxErrorLength] : text;
    }
}

/// <summary>Exponential backoff for outbox retries: <c>min(max, base·2^(attempts−1))</c> with ±20 % jitter.</summary>
public static class OutboxBackoff
{
    public const double JitterFraction = 0.2;

    /// <param name="attempts">Failed attempts so far, including the one just made (≥ 1).</param>
    /// <param name="baseDelay">Delay after the first failure.</param>
    /// <param name="maxDelay">Cap, applied before and after jitter.</param>
    /// <param name="jitterSample">Uniform sample in [0,1); 0.5 means no jitter.</param>
    public static TimeSpan Compute(int attempts, TimeSpan baseDelay, TimeSpan maxDelay, double jitterSample)
    {
        var exponent = Math.Clamp(attempts - 1, 0, 30);
        var raw = Math.Min(maxDelay.TotalMilliseconds, baseDelay.TotalMilliseconds * Math.Pow(2, exponent));
        var jitter = 1 + (Math.Clamp(jitterSample, 0, 1) * 2 - 1) * JitterFraction;
        return TimeSpan.FromMilliseconds(Math.Min(maxDelay.TotalMilliseconds, raw * jitter));
    }
}
