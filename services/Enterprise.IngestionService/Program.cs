using Enterprise.IngestionService;
using Enterprise.IngestionService.Webhooks;
using Enterprise.Shared.Web.Auth;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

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

builder.Services.AddIngestionService(builder.Configuration);

var app = builder.Build();

// No UseHttpsRedirection (BE-S-11): TLS terminates in front of the container and Meta's POSTs must not be redirected.
// No authentication middleware: the X-Hub-Signature-256 HMAC is the webhook's authentication.
app.UseSmaPipelineHead();
app.UseRouting();
app.UseRateLimiter();

app.MapInstagramWebhook();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains(IngestionServiceCollectionExtensions.ReadyTag),
});

app.Run();

/// <summary>Entry point; public partial so integration tests can host it with WebApplicationFactory.</summary>
public partial class Program;
