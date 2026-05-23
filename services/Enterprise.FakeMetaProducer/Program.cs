using Enterprise.FakeMetaProducer;
using Enterprise.FakeMetaProducer.Models;
using Enterprise.FakeMetaProducer.Models.Config;
using Enterprise.FakeMetaProducer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions;
using Microsoft.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;

var builder = Host.CreateApplicationBuilder(args);

builder.Configuration
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true);


// Bind Kafka Config
var kafkaConfig = builder.Configuration
    .GetSection("Kafka")
    .Get<KafkaConfig>()
    ?? throw new Exception("Kafka configuration missing.");


// Read CSV Path
var csvPath = builder.Configuration["CsvPath"]
              ?? throw new Exception("CsvPath missing.");


// Dependency Injection
builder.Services.AddSingleton(kafkaConfig);

builder.Services.AddSingleton(
    new CsvCommentReader(csvPath));

builder.Services.AddSingleton<KafkaProducerService>();

builder.Services.AddSingleton<CommentReplayService>();


using var host = builder.Build();


// Run Replay
var replayService = host.Services
    .GetRequiredService<CommentReplayService>();

await replayService.RunAsync();