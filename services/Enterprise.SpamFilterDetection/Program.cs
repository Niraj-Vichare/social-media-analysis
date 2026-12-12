using Enterprise.SpamFilterDetection.Configuration;
using Enterprise.SpamFilterDetection.Redis;
using Enterprise.SpamFilterDetection.Scoring;
using Enterprise.SpamFilterDetection.Services;
using Enterprise.SpamFilterDetection.Signals;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
if (builder.Environment.IsDevelopment())
    builder.Logging.AddSimpleConsole(o => o.IncludeScopes = true);
else
    builder.Logging.AddJsonConsole(o =>
    {
        o.IncludeScopes = true;
        o.UseUtcTimestamp = true;
        o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    });

// Redis (Redis:Configuration may carry a password: env only). Fail fast when missing; tolerate Redis being down at
// startup (AbortOnConnectFail=false) — Redis-backed signals then fail in isolation until it is reachable.
var redisConfiguration = builder.Configuration["Redis:Configuration"];
if (string.IsNullOrWhiteSpace(redisConfiguration))
    throw new InvalidOperationException("Redis:Configuration is required.");
var redisOptions = ConfigurationOptions.Parse(redisConfiguration);
redisOptions.AbortOnConnectFail = false;
redisOptions.ClientName ??= "spam-detection";
var redis = await ConnectionMultiplexer.ConnectAsync(redisOptions);
builder.Services.AddSingleton<IConnectionMultiplexer>(redis);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ISpamSignalStore, RedisSpamSignalStore>();
builder.Services.AddSingleton<ISpamSignal, KeywordSignal>();
builder.Services.AddSingleton<ISpamSignal, DuplicateHashSignal>();
builder.Services.AddSingleton<ISpamSignal, VelocitySignal>();
builder.Services.AddSingleton<ISpamSignal, UsernamePatternSignal>();
builder.Services.AddSingleton<ISpamScorer, NoisyOrSpamScorer>();

builder.Services.AddOptions<SpamScoringOptions>()
    .Bind(builder.Configuration.GetSection(SpamScoringOptions.Section))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<SpamScoringOptions>, SpamScoringOptionsValidator>();

builder.Services.AddGrpc(o => o.EnableDetailedErrors = false);
builder.Services.AddGrpcHealthChecks().AddCheck<RedisHealthCheck>("redis");

var app = builder.Build();

app.MapGrpcService<SpamDetectionGrpcService>();
app.MapGrpcHealthChecksService();

app.Run();
