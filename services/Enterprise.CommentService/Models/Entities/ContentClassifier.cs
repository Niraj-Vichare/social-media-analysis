// Models/Entities/ContentClassification.cs
using Enterprise.CommentService.Models.Enums;

namespace Enterprise.CommentService.Models.Entities
{
    public class ContentClassification
    {
        public int ClassificationId { get; set; }
        public int CommentId { get; set; }
        public int CreatorId { get; set; }
        public string Labels { get; set; } = "[]";
        public ContentLabel PrimaryLabel { get; set; }
        public decimal PrimaryScore { get; set; }
        public decimal? SentimentScore { get; set; }
        public string? SentimentLabel { get; set; }
        public TierUsed TierUsed { get; set; }
        public string ModelVersion { get; set; } = "v1";
        public int? LatencyMs { get; set; }
        public DateTimeOffset ClassifiedAt { get; set; } = DateTimeOffset.UtcNow;
    }
}