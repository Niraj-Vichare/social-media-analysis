using Enterprise.CreatorService.Configuration;
using Enterprise.CreatorService.Endpoints;
using Enterprise.CreatorService.GrpcApi;
using Enterprise.CreatorService.Security;
using Enterprise.Shared.Web.Auth;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

// creator-service: identity & token authority (ADR-0001, TARGET_SPEC §2/§3).
// Kestrel endpoints come from configuration: Rest http://+:8080 (Http1, behind the gateway) and
// Grpc http://+:8081 (Http2/h2c, internal only: not published by compose, not routed by the gateway).
var builder = WebApplication.CreateBuilder(args);

// Defence in depth for BE-S-19: no HttpClient request/URI logging below Warning, whatever appsettings says.
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = CreatorServiceRegistration.MaxRequestBodyBytes);

var jwtOptions = builder.Configuration.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
var signingKey = SigningKeyProvider.LoadOrCreate(jwtOptions.PrivateKeyPath, builder.Environment.EnvironmentName);

builder.Services.AddSmaApiErrors();
builder.Services.AddSmaAuthentication(builder.Configuration, builder.Environment, signingKey.ValidationKey);
builder.Services.AddCreatorService(builder.Configuration, signingKey);

var app = builder.Build();

if (signingKey.Generated)
    app.Logger.LogWarning("Generated a new JWT signing key (kid {KeyId}) at {KeyPath}; this is only allowed outside Production",
        signingKey.KeyId, signingKey.KeyPath);

if (CreatorServiceRegistration.HasReverseProxy(app.Configuration))
    app.UseForwardedHeaders();
app.UseSmaPipelineHead();
app.UseRouting();
if (CreatorServiceRegistration.HasCors(app.Configuration))
    app.UseCors(CreatorServiceRegistration.CorsPolicy);
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") }).AllowAnonymous();
app.MapWellKnownEndpoints(app.Configuration);
app.MapAuthEndpoints();
app.MapMeEndpoints();
// Internal service-to-service API (ingestion). Anonymous by design; protected by network isolation (see class docs).
app.MapGrpcService<CreatorGrpcService>().AllowAnonymous();

app.Run();

/// <summary>Entry point; partial so that WebApplicationFactory can reference it.</summary>
public partial class Program;
