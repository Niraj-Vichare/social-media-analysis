// Models/Entities/RawComment.cs
namespace Enterprise.IngestionService.Models.Entities
{
    public class RawComment
    {
        public int CommentId { get; set; }
        public string InstagramCommentId { get; set; } = string.Empty;
        public Guid PostId { get; set; }
        public int CreatorId { get; set; }
        public string Username { get; set; } = string.Empty;
        public string UserId { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public Guid? ParentCommentId { get; set; }
        public DateTimeOffset IngestedAt { get; set; } = DateTimeOffset.UtcNow;
        public DateTimeOffset CreatedAt { get; set; }
    }
}