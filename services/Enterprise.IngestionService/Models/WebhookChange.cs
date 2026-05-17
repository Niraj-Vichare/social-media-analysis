namespace Enterprise.IngestionService.Models
{
    public class WebhookChange
    {
        public string Field { get; set; } = string.Empty;  // "comments"
        public WebhookCommentValue Value { get; set; } = new();
    }
}
