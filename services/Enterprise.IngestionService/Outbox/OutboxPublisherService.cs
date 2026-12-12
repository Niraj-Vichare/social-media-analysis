using Enterprise.IngestionService.Configuration;
using Microsoft.Extensions.Options;

namespace Enterprise.IngestionService.Outbox;

/// <summary>
/// Hosted owner of outbox delivery: loops <see cref="OutboxDispatcher.DispatchOnceAsync"/>, draining full batches
/// immediately and sleeping <c>Outbox:PollIntervalMs</c> when idle. A failing pass (e.g. Postgres down) is logged and
/// retried after the poll interval; the loop only ends on shutdown.
/// </summary>
public sealed class OutboxPublisherService(
    OutboxDispatcher dispatcher,
    IOptions<OutboxOptions> options,
    TimeProvider time,
    ILogger<OutboxPublisherService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var poll = TimeSpan.FromMilliseconds(Math.Max(50, options.Value.PollIntervalMs));
        var batchSize = Math.Max(1, options.Value.BatchSize);

        while (!stoppingToken.IsCancellationRequested)
        {
            int claimed;
            try
            {
                claimed = await dispatcher.DispatchOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Outbox publishing pass failed; retrying in {PollMs} ms", (int)poll.TotalMilliseconds);
                claimed = 0;
            }

            if (claimed >= batchSize)
                continue; // more rows are probably due

            try
            {
                await Task.Delay(poll, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
