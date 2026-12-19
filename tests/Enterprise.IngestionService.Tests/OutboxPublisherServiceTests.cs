using Enterprise.IngestionService.Configuration;
using Enterprise.IngestionService.Health;
using Enterprise.IngestionService.Outbox;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace Enterprise.IngestionService.Tests;

/// <summary>The hosted publishing loop (regression: X-15, BE-S-08): drains backlogs, survives outages, stops on shutdown.</summary>
public sealed class OutboxPublisherServiceTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    /// <summary>Runs one scripted step per claim; after the script it reports an empty outbox.</summary>
    private sealed class ScriptedRepository(params Func<int>[] steps) : IOutboxRepository
    {
        private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _claims;
        public Task Finished => _finished.Task;

        public Task<IOutboxBatch> ClaimBatchAsync(int maxRows, CancellationToken ct)
        {
            var claim = _claims++;
            if (claim >= steps.Length)
            {
                _finished.TrySetResult();
                return Task.FromResult<IOutboxBatch>(new Batch(0));
            }
            return Task.FromResult<IOutboxBatch>(new Batch(steps[claim]()));
        }
    }

    private sealed class Batch(int rows) : IOutboxBatch
    {
        public IReadOnlyList<OutboxMessage> Messages { get; } =
            Enumerable.Range(1, rows).Select(i => new OutboxMessage(i, "comments.raw", $"c{i}", "{}", 0)).ToList();
        public Task MarkPublishedAsync(long outboxId, CancellationToken ct) => Task.CompletedTask;
        public Task MarkFailedAsync(long outboxId, string error, DateTimeOffset next, CancellationToken ct) => Task.CompletedTask;
        public Task CommitAsync(CancellationToken ct) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class CountingSender : IOutboxSender
    {
        private int _sent;
        public int Sent => _sent;
        public Task SendAsync(OutboxMessage message, CancellationToken ct)
        {
            Interlocked.Increment(ref _sent);
            return Task.CompletedTask;
        }
    }

    private static OutboxPublisherService Create(IOutboxRepository repository, IOutboxSender sender, int pollMs)
    {
        var options = Microsoft.Extensions.Options.Options.Create(new OutboxOptions { BatchSize = 2, PollIntervalMs = pollMs });
        return new OutboxPublisherService(new OutboxDispatcher(repository, sender, options, TimeProvider.System, NullLogger<OutboxDispatcher>.Instance),
            options, TimeProvider.System, NullLogger<OutboxPublisherService>.Instance);
    }

    [Fact]
    public async Task Full_batches_are_drained_without_waiting_for_the_poll_interval()
    {
        var repository = new ScriptedRepository(() => 2, () => 2, () => 2);
        var sender = new CountingSender();
        using var service = Create(repository, sender, pollMs: 600_000); // a single poll wait would exceed the test's patience

        await service.StartAsync(default);
        await repository.Finished.WaitAsync(Patience);
        await service.StopAsync(default);

        Assert.Equal(6, sender.Sent);
        Assert.True(service.ExecuteTask!.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Failing_pass_does_not_end_the_loop()
    {
        var repository = new ScriptedRepository(() => throw new NpgsqlException("postgres down (test)"), () => 1);
        var sender = new CountingSender();
        using var service = Create(repository, sender, pollMs: 50);

        await service.StartAsync(default);
        await repository.Finished.WaitAsync(Patience);
        await service.StopAsync(default);

        Assert.Equal(1, sender.Sent);
    }

    [Fact]
    public async Task Health_checks_report_unreachable_dependencies_without_connection_details()
    {
        await using var dataSource = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Username=u;Password=hunter2;Timeout=2");
        var postgres = await new PostgresHealthCheck(dataSource).CheckHealthAsync(new HealthCheckContext());
        using var kafkaCheck = new KafkaHealthCheck(Microsoft.Extensions.Options.Options.Create(new KafkaOptions { BootstrapServers = "127.0.0.1:1" }));
        var kafka = await kafkaCheck.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal((HealthStatus.Unhealthy, HealthStatus.Unhealthy), (postgres.Status, kafka.Status));
        foreach (var text in new[] { postgres.Description!, kafka.Description! })
        {
            Assert.DoesNotContain("hunter2", text);
            Assert.DoesNotContain("127.0.0.1", text);
        }
    }
}
