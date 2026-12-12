using System.Text.Json.Serialization;

namespace Enterprise.CommentService.Models.Kafka
{
    public class EnrichedCommentMessage
    {
        [JsonPropertyName("comment_id")]
        public long CommentId { get; set; }          // long not int — Flink sends 3.41E+16

        [JsonPropertyName("instagram_comment_id")]
        public string InstagramCommentId { get; set; } = string.Empty;

        [JsonPropertyName("post_id")]
        public string PostId { get; set; } = string.Empty;

        [JsonPropertyName("creator_id")]
        public int CreatorId { get; set; }

        [JsonPropertyName("username")]
        public string Username { get; set; } = string.Empty;

        [JsonPropertyName("user_id")]
        public string UserId { get; set; } = string.Empty;

        [JsonPropertyName("comment_text")]           // Flink sends "comment_text" not "text"
        public string Text { get; set; } = string.Empty;

        [JsonPropertyName("parent_comment_id")]
        public string? ParentCommentId { get; set; }

        [JsonPropertyName("created_at")]
        public DateTimeOffset CreatedAt { get; set; }

        [JsonPropertyName("is_spam")]
        public bool IsSpam { get; set; }

        [JsonPropertyName("spam_score")]
        public float SpamScore { get; set; }

        [JsonPropertyName("signal_scores")]
        public Dictionary<string, float> SignalScores { get; set; } = new();

        [JsonPropertyName("triggered_signals")]
        public List<string> TriggeredSignals { get; set; } = new();

        [JsonPropertyName("language")]
        public string Language { get; set; } = "unknown";

        [JsonPropertyName("language_confidence")]
        public float LanguageConfidence { get; set; }

        [JsonPropertyName("content_label")]          // Flink sends "content_label" not "primary_label"
        public string PrimaryLabel { get; set; } = string.Empty;

        [JsonPropertyName("content_confidence")]     // Flink sends "content_confidence" not "primary_score"
        public float PrimaryScore { get; set; }

        [JsonPropertyName("content_tier")]           // Flink sends "content_tier" not "tier_used"
        public string TierUsed { get; set; } = string.Empty;

        [JsonPropertyName("enriched_at")]            // Flink sends "enriched_at" not "processed_at"
        public DateTimeOffset ProcessedAt { get; set; }

        [JsonPropertyName("processing_ms")]          // Flink sends "processing_ms"
        public int TotalPipelineLatencyMs { get; set; }
    }

}
