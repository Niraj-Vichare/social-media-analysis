using Enterprise.SpamFilterDetection.BusinessLogic;
using Enterprise.SpamFilterDetection.Configuration;
using Enterprise.SpamFilterDetection.Redis;
using Enterprise.SpamFilterDetection.Repositories;
using Enterprise.SpamFilterDetection.Scoring;
using Enterprise.SpamFilterDetection.Services;
using Enterprise.SpamFilterDetection.Signals;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddGrpc();

builder.Services.Configure<SignalWeightsConfig>(builder.Configuration.GetSection("SignalWeights"));
#region Cache System
// Redis Connection
builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
{
    return ConnectionMultiplexer.Connect(new ConfigurationOptions
    {
        EndPoints =
        {
            {
                builder.Configuration["RedisConnection:HostName"],
                int.Parse(builder.Configuration["RedisConnection:Port"])
            }
        },
        User = builder.Configuration["RedisConnection:UserName"],   
        Password = builder.Configuration["RedisConnection:Password"],
        AbortOnConnectFail = false
    });
});
builder.Services.AddSingleton<ICacheService,CacheService>();
#endregion

# region Database System
builder.Services.AddScoped<ISpamSignal, KeywordSignal>();
builder.Services.AddScoped<ISpamSignal, VelocitySignal>();
builder.Services.AddScoped<ISpamSignal, DuplicateHashSignal>();
builder.Services.AddScoped<ISpamSignal, UsernamePatternSignal>();

// Pattern provider chain
builder.Services.AddScoped<ISpamPatternRepository, SpamPatternRepository>();
builder.Services.AddScoped<IPatternProvider, PatternProvider>();

// Scorer
builder.Services.AddScoped<ISpamScorer, WeightedSpamScorer>();

// gRPC service
builder.Services.AddScoped<SpamDetectionGrpcService>();


#endregion

builder.Services.AddMemoryCache();

var app = builder.Build();

// Configure the HTTP request pipeline.
app.MapGrpcService<SpamDetectionGrpcService>();
app.MapGet("/", () => "Communication with gRPC endpoints must be made through a gRPC client. To learn how to create a client, visit: https://go.microsoft.com/fwlink/?linkid=2086909");

app.Run();
