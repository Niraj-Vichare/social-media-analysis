using Enterprise.CommentService.Repositories;

namespace Enterprise.CommentService.Extension
{
    public static class RepositoriesRegistration
    {
        public static IServiceCollection AddRepositories(this IServiceCollection services)
        {
            services.AddScoped<ICommentRepository, CommentRepository>(); 

            return services;
        }
    }
}
