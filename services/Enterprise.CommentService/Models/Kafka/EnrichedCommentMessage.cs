// Models/Kafka/EnrichedCommentMessage.cs
namespace Enterprise.CommentService.Models.Kafka
{
    /// <summary>
    /// Represents the JSON message Flink publishes to comments.enriched topic.
    /// Contains the original comment data PLUS results from all three gRPC services.
    /// 
    /// IMPORTANT:
    /// - IDs are strings not Guid — Flink/Java serializes UUIDs as strings
    /// - Scores are float not decimal — Java uses float
    /// - Must match exactly what FlinkProcessor serializes — any mismatch
    ///   causes silent deserialization failures (null fields, no exception)
    /// </summary>
    public class EnrichedCommentMessage
    {
        // Original comment data (from comments.raw) 
        // These come from the webhook payload Flink consumed originally

        public int CommentId { get; set; }
        public string InstagramCommentId { get; set; } = string.Empty;
        public string PostId { get; set; } = string.Empty;
        public int CreatorId { get; set; }
        public string Username { get; set; } = string.Empty;
        public string UserId { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public string? ParentCommentId { get; set; }
        public DateTimeOffset CreatedAt { get; set; }                  // original Instagram timestamp

        // From SpamFilterDetection gRPC
        public bool IsSpam { get; set; }
        public float SpamScore { get; set; }

        // {"keyword_match": 0.9, "velocity": 0.4, "duplicate_hash": 0.0}
        public Dictionary<string, float> SignalScores { get; set; } = new();

        // ["keyword_match", "velocity"] — only signals that actually fired
        public List<string> TriggeredSignals { get; set; } = new();

        // From LanguageDetection gRPC 
        public string Language { get; set; } = "unknown";
        public float LanguageConfidence { get; set; }

        // From ContentClassifier gRPC 
        public string PrimaryLabel { get; set; } = string.Empty;  // "Query / Question"
        public float PrimaryScore { get; set; }                  // 0.91
        public string TierUsed { get; set; } = string.Empty;  // "tier1" | "tier2" | "tier3"
        public string Reason { get; set; } = string.Empty;  // Gemini explanation if tier3

        // [{"label": "question", "score": 0.91}, {"label": "abusive", "score": 0.12}]
        public List<LabelScore> AllLabels { get; set; } = new();

        // Pipeline metadata
        // Flink adds these after all gRPC calls complete

        public DateTimeOffset ProcessedAt { get; set; }  // when Flink finished
        public int TotalPipelineLatencyMs { get; set; }  // total time across all 3 services
    }

    public class LabelScore
    {
        public string Label { get; set; } = string.Empty;
        public float Score { get; set; }
    }
}