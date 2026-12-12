namespace Enterprise.FakeMetaProducer;

/// <summary>Kafka connection settings (section <c>Kafka</c>; env <c>Kafka__BootstrapServers</c>, <c>Kafka__RawTopic</c>).</summary>
public sealed class KafkaOptions
{
    public const string Section = "Kafka";

    /// <summary>Broker list. Default matches the compose network (TARGET_SPEC §10).</summary>
    public string BootstrapServers { get; set; } = "kafka:29092";

    /// <summary>Topic that receives <c>comments.raw</c> v1 messages.</summary>
    public string RawTopic { get; set; } = "comments.raw";
}

/// <summary>Replay settings (section <c>Producer</c>).</summary>
public sealed class ProducerOptions
{
    public const string Section = "Producer";

    /// <summary>Path of the synthetic CSV (TARGET_SPEC §11), relative to the working directory.</summary>
    public string CsvPath { get; set; } = "Data/demo_comments.csv";

    /// <summary>Pause between messages, to look like a live stream (0 = as fast as possible).</summary>
    public int DelayBetweenMessagesMs { get; set; } = 100;

    /// <summary>
    /// Shift all CSV timestamps so the newest equals "now" (UTC), preserving their spacing. Analytics default
    /// to the last 30 days of <c>created_at</c>, so the demo enables this.
    /// </summary>
    public bool RebaseTimestamps { get; set; }
}
