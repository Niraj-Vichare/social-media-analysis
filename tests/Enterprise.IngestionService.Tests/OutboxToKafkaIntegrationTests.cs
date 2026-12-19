using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Enterprise.IngestionService.Configuration;
using Enterprise.IngestionService.Health;
using Enterprise.IngestionService.Outbox;
using Enterprise.IngestionService.Persistence;
using Enterprise.Shared.Contracts;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.Kafka;
using Xunit;

namespace Enterprise.IngestionService.Tests;

/// <summary>
/// The whole delivery path against a real Postgres and a real broker (regression: X-15, BE-S-08): a comment accepted
/// while Kafka is down is kept and delivered, exactly once, after Kafka is back. Requires Docker.
/// </summary>
[Trait("Category", "Integration")]
public sealed class OutboxToKafkaIntegrationTests(PostgresFixture db) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private readonly KafkaContainer _kafka = new KafkaBuilder().WithImage("confluentinc/cp-kafka:7.6.0").Build();

    public Task InitializeAsync() => _kafka.StartAsync();

    public Task DisposeAsync() => _kafka.DisposeAsync().AsTask();

    private async Task<int> DispatchAsync(string bootstrapServers)
    {
        using var sender = new KafkaOutboxSender(Microsoft.Extensions.Options.Options.Create(
            new KafkaOptions { BootstrapServers = bootstrapServers, MessageTimeoutMs = bootstrapServers.EndsWith(":1") ? 1000 : 15_000 }));
        // Zero backoff: the retry is due immediately, so the test does not have to wait.
        var options = Microsoft.Extensions.Options.Options.Create(new OutboxOptions { BaseBackoffMs = 0, MaxBackoffMs = 0 });
        return await new OutboxDispatcher(new PostgresOutboxRepository(db.DataSource), sender, options, TimeProvider.System,
            NullLogger<OutboxDispatcher>.Instance).DispatchOnceAsync(default);
    }

    private async Task<(int Attempts, bool Published, string? Error)> RowAsync(string commentId)
    {
        await using var cmd = db.DataSource.CreateCommand("SELECT attempts, published_at IS NOT NULL, last_error FROM ingestion.outbox WHERE message_key = @id");
        cmd.Parameters.AddWithValue("id", commentId);
        await using var reader = await cmd.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetInt32(0), reader.GetBoolean(1), reader.IsDBNull(2) ? null : reader.GetString(2));
    }

    [Fact]
    public async Task Comment_accepted_during_a_kafka_outage_is_delivered_once_after_recovery()
    {
        var kafka = _kafka.GetBootstrapAddress();
        using (var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = kafka }).Build())
            await admin.CreateTopicsAsync([new TopicSpecification { Name = KafkaTopics.Raw, NumPartitions = 1, ReplicationFactor = 1 }]);
        const string id = "17841400000000042";
        Assert.True(await new PostgresIngestionStore(db.DataSource).TryEnqueueAsync(new RawCommentV1
        {
            EventId = Guid.NewGuid(), Source = "webhook", CommentId = id, PostId = "p1", CreatorId = 1001, UserId = "u1",
            Username = "someone", Text = "héllo 😍", CreatedAt = DateTimeOffset.UtcNow, IngestedAt = DateTimeOffset.UtcNow,
        }, KafkaTopics.Raw, default));

        Assert.Equal(1, await DispatchAsync("127.0.0.1:1"));
        var failed = await RowAsync(id);
        Assert.Equal((1, false), (failed.Attempts, failed.Published));
        Assert.Contains("ProduceException", failed.Error);

        Assert.Equal(1, await DispatchAsync(kafka));
        Assert.Equal((1, true, null), await RowAsync(id));
        Assert.Equal(0, await DispatchAsync(kafka)); // nothing left to send

        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig { BootstrapServers = kafka, GroupId = "test", EnablePartitionEof = true }).Build();
        consumer.Assign(new TopicPartitionOffset(KafkaTopics.Raw, 0, Offset.Beginning));
        var record = consumer.Consume(TimeSpan.FromSeconds(15));
        Assert.NotNull(record?.Message);
        Assert.Equal(id, record.Message.Key);
        Assert.Equal("héllo 😍", ContractJson.Deserialize<RawCommentV1>(record.Message.Value).Text);
        Assert.True(consumer.Consume(TimeSpan.FromSeconds(15))?.IsPartitionEOF); // exactly one message
    }

    [Fact]
    public async Task Health_checks_are_healthy_when_dependencies_answer()
    {
        using var kafka = new KafkaHealthCheck(Microsoft.Extensions.Options.Options.Create(new KafkaOptions { BootstrapServers = _kafka.GetBootstrapAddress() }));
        Assert.Equal(HealthStatus.Healthy, (await kafka.CheckHealthAsync(new HealthCheckContext())).Status);
        Assert.Equal(HealthStatus.Healthy, (await new PostgresHealthCheck(db.DataSource).CheckHealthAsync(new HealthCheckContext())).Status);
    }
}
