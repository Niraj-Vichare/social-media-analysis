using Enterprise.CreatorService.BusinessLogic;
using Enterprise.CreatorService.Repositories;
using Enterprise.CreatorService.Services;

var builder = WebApplication.CreateBuilder(args);

// REST
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// gRPC
builder.Services.AddGrpc();

// App services
builder.Services.AddScoped<ICreatorRepository, CreatorRepository>();
builder.Services.AddScoped<ICreatorService,CreatorService>();
builder.Services.AddHostedService<TokenRefreshService>();
builder.Services.AddHttpClient();

builder.Services.AddCors(options =>
    options.AddPolicy("AllowDashboard", policy =>
        policy.WithOrigins("http://localhost:5173", "http://localhost:5174")
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials()));

var app = builder.Build();

app.UseMiddleware<ExceptionMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("AllowDashboard");
app.UseAuthorization();

// REST endpoints — dashboard
app.MapControllers();

// gRPC endpoints — IngestionService
app.MapGrpcService<CreatorGrpcService>();

app.Run();