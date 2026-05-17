using Enterprise.CommentService.BusinessLogic.Interface;

namespace Enterprise.CommentService.Extension
{
    public static class ServiceRegistration
    {
        public static IServiceCollection AddBusinessServices(this IServiceCollection services)
        {
            services.AddScoped<ICommentService, CommentService>();
            return services;
        }
    }
}
