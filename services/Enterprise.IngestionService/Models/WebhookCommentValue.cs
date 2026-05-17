using System.Text.Json.Serialization;

namespace Enterprise.IngestionService.Models
{
    public class WebhookCommentValue
    {
        [JsonPropertyName("id")]
        public string CommentId { get; set; } = string.Empty;  // Instagram comment ID

        [JsonPropertyName("text")]
        public string Text { get; set; } = string.Empty;

        [JsonPropertyName("from")]
        public WebhookCommentFrom From { get; set; } = new();

        [JsonPropertyName("media")]
        public WebhookCommentMedia Media { get; set; } = new();

        [JsonPropertyName("parent_id")]
        public string? ParentId { get; set; }                  // null if top-level

        [JsonPropertyName("timestamp")]
        public string Timestamp { get; set; } = string.Empty;  // ISO 8601
    }

    public class WebhookCommentFrom
    {
        [JsonPropertyName("id")]
        public string UserId { get; set; } = string.Empty;

        [JsonPropertyName("username")]
        public string Username { get; set; } = string.Empty;
    }

    public class WebhookCommentMedia
    {
        [JsonPropertyName("id")]
        public string MediaId { get; set; } = string.Empty;  // Instagram post ID
    }
}
