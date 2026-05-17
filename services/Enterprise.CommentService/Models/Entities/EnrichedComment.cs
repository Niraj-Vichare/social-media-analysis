// Models/Entities/EnrichedComment.cs
using Enterprise.CommentService.Models.Enums;

namespace Enterprise.CommentService.Models.Entities
{
    public class EnrichedComment
    {
        public int EnrichedId { get; set; }
        public int CommentId { get; set; }
        public string InstagramCommentId { get; set; }
        public int CreatorId { get; set; }
        public string Language { get; set; } = "unknown";
        public decimal LanguageConfidence { get; set; }
        public decimal SpamScore { get; set; }
        public bool IsSpam { get; set; }
        public string SignalScores { get; set; } = "{}";   // JSONB

        // Enum — stored as string in DB
        public ModerationStatus ModerationStatus { get; set; } = ModerationStatus.Pending;

        public DateTimeOffset? ReviewedAt { get; set; }
        public DateTimeOffset EnrichedAt { get; set; } = DateTimeOffset.UtcNow;
    }
}