using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using StackExchange.Redis;
using Enterprise.CommentService.BusinessLogic.Interface;
using Enterprise.CommentService.BusinessLogic;
using Enterprise.CommentService.Kafka;
using Enterprise.IngestionService.Kafka;
using Enterprise.Shared.Kafka;

namespace Enterprise.CommentService.Extension
{
    public static class InfrastructureRegistration
    {
        public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
        {
            Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true; // Enable snake_case mapping

            var redisConn = configuration.GetConnectionString("Redis");
            if (!string.IsNullOrEmpty(redisConn))
            {
                services.AddSingleton<IConnectionMultiplexer>(ConnectionMultiplexer.Connect(redisConn));
                services.AddScoped<IRedisCacheService, RedisCacheService>();
            }

            services.AddSingleton<IKafkaProducer, KafkaProducer>();

            services.AddHostedService<EnrichCommentConsumer>();

            return services;
        }
    }
}
