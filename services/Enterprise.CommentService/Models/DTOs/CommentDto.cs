// Models/DTOs/CommentDto.cs
using Enterprise.CommentService.Models.Enums;

namespace Enterprise.CommentService.Models.DTOs
{
    public class CommentDto
    {
        // ── raw_comments 
        public int CommentId { get; set; }
        public Guid PostId { get; set; }
        public int CreatorId { get; set; }
        public string Username { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public Guid? ParentCommentId { get; set; }
        public DateTimeOffset CreatedAt { get; set; }

        // ── enriched_comments 
        public string Language { get; set; } = string.Empty;
        public decimal LanguageConfidence { get; set; }
        public decimal SpamScore { get; set; }
        public bool IsSpam { get; set; }
        public ModerationStatus ModerationStatus { get; set; }

        // ── content_classifications 
        public ContentLabel? PrimaryLabel { get; set; }
        public decimal? PrimaryScore { get; set; }
        public TierUsed? TierUsed { get; set; }
    }
}