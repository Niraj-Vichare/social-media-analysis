using Enterprise.CreatorService.Protos;
using Enterprise.IngestionService.Kafka;
using Enterprise.IngestionService.Middleware;
using Enterprise.IngestionService.Models;
using Enterprise.IngestionService.Services;
using Enterprise.Shared.Kafka;
using Enterprise.Shared.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Settings
builder.Services.Configure<MetaSettings>(
    builder.Configuration.GetSection("Meta"));
builder.Services.Configure<KafkaConfig>(
    builder.Configuration.GetSection("Kafka"));

// gRPC client CreatorService
builder.Services.AddGrpcClient<CreatorService.CreatorServiceClient>(options =>
{
    options.Address = new Uri(
        builder.Configuration["Grpc:CreatorServiceUrl"]
        ?? throw new InvalidOperationException(
            "Missing Grpc:CreatorServiceUrl"));
});

// App services
builder.Services.AddSingleton<IKafkaProducer, KafkaProducer>();
builder.Services.AddScoped<ICreatorServiceClient, CreatorServiceClient>();
builder.Services.AddScoped<ISignatureValidator, SignatureValidator>();
builder.Services.AddScoped<IWebhookService, WebhookService>();

var app = builder.Build();

app.UseMiddleware<ExceptionMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseAuthorization();
app.MapControllers();

app.Run();