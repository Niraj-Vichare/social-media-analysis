namespace Enterprise.IngestionService.Models
{
    public class WebhookPayload
    {
        public string Object { get; set; } = string.Empty;
        public List<WebhookEntry> Entry { get; set; } = new();
    }
}
