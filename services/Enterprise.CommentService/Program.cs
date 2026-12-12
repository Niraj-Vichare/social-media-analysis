using Enterprise.CommentService.Infrastructure;
using Enterprise.Shared.Web.Auth;
using Enterprise.Shared.Web.Api;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

// Structured JSON logs in containers; scopes carry correlation_id (Shared.Web CorrelationIdMiddleware).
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

builder.Services.AddSmaAuthentication(builder.Configuration, builder.Environment);
builder.Services.AddSmaApiErrors();
builder.Services.AddControllers().UseApiResponseForInvalidModelState();
builder.Services.AddCommentServiceInfrastructure(builder.Configuration);

// CORS only when origins are configured (X-14). Production traffic is same-origin through the gateway.
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
if (corsOrigins.Length > 0)
{
    builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
        .WithOrigins(corsOrigins)
        .WithMethods("GET", "PATCH")
        .WithHeaders("Authorization", "Content-Type", "X-Correlation-Id")));
}

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen();
}

var app = builder.Build();

app.UseSmaPipelineHead();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

if (corsOrigins.Length > 0) app.UseCors();

app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains(ServiceCollectionExtensions.ReadyTag) })
    .AllowAnonymous();
app.MapControllers();

app.Run();

/// <summary>Entry point; partial so WebApplicationFactory-based tests can reference it.</summary>
public partial class Program;
