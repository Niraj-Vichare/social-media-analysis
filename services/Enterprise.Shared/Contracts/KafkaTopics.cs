namespace Enterprise.Shared.Contracts;

/// <summary>Topic names (TARGET_SPEC §4). Services may override via configuration.</summary>
public static class KafkaTopics
{
    public const string Raw = "comments.raw";
    public const string Enriched = "comments.enriched";
    public const string DeadLetter = "comments.dlq";
}
