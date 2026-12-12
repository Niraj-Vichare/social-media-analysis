using System.ComponentModel.DataAnnotations;
using Enterprise.Shared.Contracts;

namespace Enterprise.CommentService.Configuration;

/// <summary>
/// Kafka settings for the enriched-comment consumer and the DLQ producer (config section <c>Kafka</c>, TARGET_SPEC §10).
/// Validated at startup; a missing bootstrap address is fatal.
/// </summary>
public sealed class KafkaOptions
{
    public const string SectionName = "Kafka";

    [Required] public string BootstrapServers { get; set; } = "kafka:29092";
    [Required] public string EnrichedTopic { get; set; } = KafkaTopics.Enriched;
    [Required] public string DlqTopic { get; set; } = KafkaTopics.DeadLetter;
    [Required] public string GroupId { get; set; } = "comment-service";
}

/// <summary>Moderation routing settings (config section <c>Moderation</c>, TARGET_SPEC §8 D5).</summary>
public sealed class ModerationOptions
{
    public const string SectionName = "Moderation";

    /// <summary>Non-spam comments with <c>spam_score</c> at or above this value go to the moderation queue.</summary>
    [Range(0.0, 1.0)] public double ReviewThreshold { get; set; } = 0.40;
}
