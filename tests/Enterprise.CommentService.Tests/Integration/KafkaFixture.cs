using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Testcontainers.Kafka;
using Xunit;

namespace Enterprise.CommentService.Tests.Integration;

/// <summary>Starts the broker version used by docker-compose. Requires a running Docker daemon.</summary>
public sealed class KafkaFixture : IAsyncLifetime
{
    private readonly KafkaContainer _container = new KafkaBuilder().WithImage("confluentinc/cp-kafka:7.6.0").Build();

    public string BootstrapServers => _container.GetBootstrapAddress();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    /// <summary>Creates a single-partition topic, so message order and offsets are deterministic.</summary>
    public Task<string> CreateTopicAsync(string prefix) => CreateNamedTopicAsync($"{prefix}.{Guid.NewGuid():N}");

    /// <summary>Same, with an exact name (the DLQ contract only accepts the real topic names as <c>source_topic</c>).</summary>
    public async Task<string> CreateNamedTopicAsync(string name)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = BootstrapServers }).Build();
        await admin.CreateTopicsAsync([new TopicSpecification { Name = name, NumPartitions = 1, ReplicationFactor = 1 }]);
        return name;
    }

    public async Task ProduceAsync(string topic, params (string Key, string Value)[] messages)
    {
        using var producer = new ProducerBuilder<string, string>(new ProducerConfig { BootstrapServers = BootstrapServers, Acks = Acks.All }).Build();
        foreach (var (key, value) in messages)
            await producer.ProduceAsync(topic, new Message<string, string> { Key = key, Value = value });
    }

    /// <summary>The group's committed offset for partition 0 (the next offset to read), or null when nothing is committed.</summary>
    public long? CommittedOffset(string topic, string groupId)
    {
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig { BootstrapServers = BootstrapServers, GroupId = groupId }).Build();
        var offset = consumer.Committed([new TopicPartition(topic, 0)], TimeSpan.FromSeconds(10)).Single().Offset;
        return offset == Offset.Unset ? null : offset.Value;
    }

    /// <summary>Reads one message from the start of <paramref name="topic"/>; null when none arrives in time.</summary>
    public ConsumeResult<string, string>? ReadFirst(string topic)
    {
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = BootstrapServers, GroupId = $"reader-{Guid.NewGuid():N}", EnableAutoCommit = false,
        }).Build();
        consumer.Assign(new TopicPartitionOffset(topic, 0, Offset.Beginning));
        return consumer.Consume(TimeSpan.FromSeconds(15));
    }
}
