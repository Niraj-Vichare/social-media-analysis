using Confluent.Kafka;
using Enterprise.CommentService.Configuration;
using Microsoft.Extensions.Options;

namespace Enterprise.CommentService.Messaging;

/// <summary>
/// Background consumer of <c>Kafka:EnrichedTopic</c> (TARGET_SPEC §6). Auto-commit is off; an offset is committed only after
/// <see cref="EnrichedMessageHandler"/> has persisted or dead-lettered the record. If the handler throws (e.g. the DLQ is
/// unreachable), the consumer seeks back to the same offset and retries after a bounded backoff, so nothing is ever skipped
/// (fixes X-08/BE-C-06). On shutdown the in-flight record is left uncommitted (redelivered; writes are idempotent) and the
/// consumer leaves the group cleanly. Logs carry topic/partition/offset/key only, never payloads.
/// </summary>
public sealed class EnrichedCommentConsumer(
    EnrichedMessageHandler handler,
    IOptions<KafkaOptions> options,
    ILogger<EnrichedCommentConsumer> logger) : BackgroundService
{
    private static readonly TimeSpan MaxHandlerBackoff = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ConsumeErrorBackoff = TimeSpan.FromSeconds(1);
    private const int SessionTimeoutMs = 30_000;
    private const int MaxPollIntervalMs = 300_000;

    private readonly KafkaOptions _options = options.Value;

    // Consume() blocks; run the loop on its own long-running task so host startup is not held up.
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.Factory.StartNew(() => RunAsync(stoppingToken), stoppingToken, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
            {
                BootstrapServers = _options.BootstrapServers,
                GroupId = _options.GroupId,
                ClientId = "comment-service",
                EnableAutoCommit = false,
                EnableAutoOffsetStore = false,
                AutoOffsetReset = AutoOffsetReset.Earliest,
                SessionTimeoutMs = SessionTimeoutMs,
                MaxPollIntervalMs = MaxPollIntervalMs,
            })
            .SetErrorHandler((_, e) =>
            {
                if (e.IsFatal) logger.LogCritical("Fatal Kafka consumer error {Code}: {Reason}", e.Code, e.Reason);
                else logger.LogWarning("Kafka consumer error {Code}: {Reason}", e.Code, e.Reason);
            })
            .Build();

        consumer.Subscribe(_options.EnrichedTopic);
        logger.LogInformation("Consuming {Topic} as group {GroupId}", _options.EnrichedTopic, _options.GroupId);

        try
        {
            await ConsumeLoopAsync(consumer, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown while backing off; the in-flight record (if any) is uncommitted and will be redelivered.
        }
        finally
        {
            try
            {
                consumer.Close(); // leave the group so partitions rebalance immediately
                logger.LogInformation("Kafka consumer closed");
            }
            catch (KafkaException ex)
            {
                logger.LogWarning(ex, "Kafka consumer close failed; the group will rebalance after the session timeout");
            }
        }
    }

    private async Task ConsumeLoopAsync(IConsumer<string, string> consumer, CancellationToken ct)
    {
        var consecutiveFailures = 0;
        while (!ct.IsCancellationRequested)
        {
            ConsumeResult<string, string>? result;
            try
            {
                result = consumer.Consume(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (ConsumeException ex) when (!ex.Error.IsFatal)
            {
                logger.LogWarning("Kafka consume error {Code}: {Reason}", ex.Error.Code, ex.Error.Reason);
                await Task.Delay(ConsumeErrorBackoff, ct).ConfigureAwait(false);
                continue;
            }

            if (result is null || result.IsPartitionEOF) continue;

            var record = new ConsumedMessage(result.Topic, result.Partition.Value, result.Offset.Value, result.Message.Key, result.Message.Value);
            try
            {
                await handler.HandleAsync(record, ct);
                consecutiveFailures = 0;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return; // not committed → redelivered after restart
            }
            catch (Exception ex)
            {
                // Neither persisted nor dead-lettered: rewind and retry later; never commit past this offset.
                consecutiveFailures++;
                var wait = TimeSpan.FromMilliseconds(Math.Min(
                    MaxHandlerBackoff.TotalMilliseconds,
                    RetryBackoff.BaseDelay.TotalMilliseconds * Math.Pow(2, consecutiveFailures)));
                logger.LogError(ex, "Could not persist or dead-letter {Topic}[{Partition}]@{Offset}; rewinding, retry in {DelayMs} ms",
                    record.Topic, record.Partition, record.Offset, (int)wait.TotalMilliseconds);
                consumer.Seek(result.TopicPartitionOffset);
                await Task.Delay(wait, ct).ConfigureAwait(false);
                continue;
            }

            try
            {
                consumer.Commit(result);
            }
            catch (KafkaException ex)
            {
                // e.g. partition revoked during a rebalance; the record will be redelivered and the idempotent write is a no-op.
                logger.LogWarning("Offset commit failed for {Topic}[{Partition}]@{Offset}: {Reason}",
                    record.Topic, record.Partition, record.Offset, ex.Error.Reason);
            }
        }
    }
}
