namespace Enterprise.IngestionService.Models
{
    public class RawCommentMessage
    {
        public int CommentId { get; set; }   // DB generated SERIAL
        public string InstagramCommentId { get; set; } = string.Empty;
        public int CreatorId { get; set; }   // from CreatorService gRPC
        public string InstagramUserId { get; set; } = string.Empty;
        public string PostInstagramId { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public string? ParentCommentId { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset IngestedAt { get; set; } = DateTimeOffset.UtcNow;
    }
}
