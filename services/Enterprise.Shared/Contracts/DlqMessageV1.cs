using System.Text.Json.Serialization;

namespace Enterprise.Shared.Contracts;

/// <summary>comments.dlq v1 — contracts/kafka/comments.dlq.v1.schema.json</summary>
public sealed record DlqMessageV1 : IValidatableContract
{
    public static readonly string[] Stages = ["parse", "validate", "enrich", "persist"];
    public const int MaxErrorMessageLength = 500;

    [JsonPropertyName("schema_version"), JsonRequired] public int SchemaVersion { get; init; } = 1;
    [JsonPropertyName("failed_at"), JsonRequired] public DateTimeOffset FailedAt { get; init; }
    [JsonPropertyName("stage"), JsonRequired] public string Stage { get; init; } = string.Empty;
    [JsonPropertyName("error_type"), JsonRequired] public string ErrorType { get; init; } = string.Empty;
    [JsonPropertyName("error_message"), JsonRequired] public string ErrorMessage { get; init; } = string.Empty;
    [JsonPropertyName("source_topic"), JsonRequired] public string SourceTopic { get; init; } = string.Empty;
    [JsonPropertyName("source_partition"), JsonRequired] public int? SourcePartition { get; init; }
    [JsonPropertyName("source_offset"), JsonRequired] public long? SourceOffset { get; init; }
    [JsonPropertyName("attempts"), JsonRequired] public int Attempts { get; init; } = 1;
    [JsonPropertyName("payload"), JsonRequired] public string Payload { get; init; } = string.Empty;

    /// <summary>Builds a DLQ record; truncates the error message and never includes the payload in it.</summary>
    public static DlqMessageV1 Create(string stage, Exception error, string sourceTopic, int? partition, long? offset, int attempts, string payload)
    {
        var msg = error.Message.Length > MaxErrorMessageLength ? error.Message[..MaxErrorMessageLength] : error.Message;
        return new DlqMessageV1
        {
            FailedAt = DateTimeOffset.UtcNow,
            Stage = stage,
            ErrorType = error.GetType().Name,
            ErrorMessage = msg,
            SourceTopic = sourceTopic,
            SourcePartition = partition,
            SourceOffset = offset,
            Attempts = Math.Max(1, attempts),
            Payload = payload,
        };
    }

    public IReadOnlyList<string> Validate()
    {
        var e = new List<string>();
        if (SchemaVersion != 1) e.Add("schema_version must be 1");
        if (!Stages.Contains(Stage)) e.Add("stage invalid");
        if (SourceTopic is not (KafkaTopics.Raw or KafkaTopics.Enriched)) e.Add("source_topic invalid");
        if (ErrorMessage.Length > MaxErrorMessageLength) e.Add("error_message too long");
        if (Attempts < 1) e.Add("attempts must be >= 1");
        ContractJson.RequireUtc(e, "failed_at", FailedAt);
        return e;
    }
}
