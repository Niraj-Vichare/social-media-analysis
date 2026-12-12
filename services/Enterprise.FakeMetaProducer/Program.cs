using Enterprise.FakeMetaProducer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// Run-once console app: replay the CSV, then exit with ReplayRunner's exit code (compose: restart "no").
// Configuration: appsettings.json, appsettings.{DOTNET_ENVIRONMENT}.json, then env vars (Kafka__BootstrapServers, ...).
var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
builder.Services.Configure<KafkaOptions>(builder.Configuration.GetSection(KafkaOptions.Section));
builder.Services.Configure<ProducerOptions>(builder.Configuration.GetSection(ProducerOptions.Section));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IRawCommentPublisher, KafkaRawCommentPublisher>();
builder.Services.AddSingleton<ReplayRunner>();

using var host = builder.Build();
await host.StartAsync();
var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
var exitCode = await host.Services.GetRequiredService<ReplayRunner>().RunAsync(lifetime.ApplicationStopping);
await host.StopAsync();
return exitCode;
