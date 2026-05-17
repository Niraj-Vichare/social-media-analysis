// Models/DTOs/SpamCommentDto.cs
namespace Enterprise.CommentService.Models.DTOs
{
    /// <summary>
    /// Spam feed item — includes signal breakdown for the
    /// "why was this flagged" panel in the dashboard.
    /// </summary>
    public class SpamCommentDto
    {
        public int CommentId { get; set; }
        public int CreatorId { get; set; }
        // Who have done it
        public string Username { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public decimal SpamScore { get; set; }
        public bool IsSpam { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset EnrichedAt { get; set; }
        public Dictionary<string, float> SignalScores { get; set; } = new();
        public List<string> TriggeredSignals { get; set; } = new();
    }
}