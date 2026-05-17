// Models/DTOs/ModerationItemDto.cs
using Enterprise.CommentService.Models.Enums;

namespace Enterprise.CommentService.Models.DTOs
{
    /// <summary>
    /// Item in the moderation queue (spam score 0.4 – 0.8).
    /// Moderator sees comment + all context to make a decision.
    /// </summary>
    public class ModerationItemDto
    {
        public int QueueId { get; set; }
        public int CommentId { get; set; }
        public int CreatorId { get; set; }
        public string Username { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public decimal SpamScore { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public DateTimeOffset CreatedAt { get; set; }

        // Content classification context
        public ContentLabel? PrimaryLabel { get; set; }
        public decimal? PrimaryScore { get; set; }

        // Signal breakdown
        public Dictionary<string, float> SignalScores { get; set; } = new();
    }
}