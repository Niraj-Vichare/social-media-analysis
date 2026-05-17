using Enterprise.IngestionService.Models;

namespace Enterprise.IngestionService.Services
{
    public interface IWebhookService
    {
        Task ProcessAsync(WebhookPayload payload, CancellationToken ct = default);
    }

}
