// Models/Entities/ModerationQueueEntry.cs
using Enterprise.CommentService.Models.Enums;

namespace Enterprise.CommentService.Models.Entities
{
    public class ModerationQueueEntry
    {
        public int QueueId { get; set; }
        public int CommentId { get; set; }
        public int CreatorId { get; set; }
        public decimal SpamScore { get; set; }
        public string Reason { get; set; } = string.Empty;
        public ModerationStatus Status { get; set; } = ModerationStatus.Pending;
        public Guid? ReviewedBy { get; set; }
        public DateTimeOffset? ReviewedAt { get; set; }
        public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    }
}