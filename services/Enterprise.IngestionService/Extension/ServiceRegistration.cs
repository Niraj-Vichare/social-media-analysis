using Enterprise.IngestionService.Services;

namespace Enterprise.IngestionService.Extension
{
    public static class ServiceRegistration
    {
        public static void AddIngestionServices(this IServiceCollection services)
        {
            services.AddScoped<IWebhookService, WebhookService>();
            services.AddScoped<ICreatorServiceClient, CreatorServiceClient>();

        }
    }
}
