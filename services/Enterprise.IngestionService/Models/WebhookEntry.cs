namespace Enterprise.IngestionService.Models
{
    public class WebhookEntry
    {
        public string Id { get; set; } = string.Empty;  // Instagram page ID
        public long Time { get; set; }                  // Unix timestamp
        public List<WebhookChange> Changes { get; set; } = new();
    }
}
