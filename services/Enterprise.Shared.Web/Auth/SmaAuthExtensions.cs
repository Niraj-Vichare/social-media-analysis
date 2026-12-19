using Enterprise.Shared.Web.Middleware;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace Enterprise.Shared.Web.Auth;

public static class SmaAuthExtensions
{
    /// <summary>
    /// JWT validation for resource services: keys come from the issuer's JWKS via OIDC discovery (Auth:Authority).
    /// Pass <paramref name="localSigningKey"/> from the issuer itself (creator-service) to validate without a network hop.
    /// Every endpoint requires an authenticated user unless it opts out with [AllowAnonymous].
    /// </summary>
    public static IServiceCollection AddSmaAuthentication(this IServiceCollection services, IConfiguration config,
        IHostEnvironment env, SecurityKey? localSigningKey = null)
    {
        var issuer = config["Auth:Issuer"] ?? "social-media-analysis";
        var audience = config["Auth:Audience"] ?? "sma-api";
        var requireHttps = config.GetValue("Auth:RequireHttpsMetadata", true);
        if (!requireHttps && !(env.IsDevelopment() || env.IsEnvironment("Demo") || env.IsEnvironment("Testing")))
            throw new InvalidOperationException("Auth:RequireHttpsMetadata=false is only allowed in Development/Demo/Testing.");

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentCreator, HttpCurrentCreator>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.MapInboundClaims = false;
                o.RequireHttpsMetadata = requireHttps;
                if (localSigningKey is null)
                {
                    o.Authority = config["Auth:Authority"]
                        ?? throw new InvalidOperationException("Auth:Authority is required.");
                }
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = issuer,
                    ValidateAudience = true,
                    ValidAudience = audience,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = SmaClaims.Name,
                    IssuerSigningKey = localSigningKey,
                    ValidateIssuerSigningKey = true,
                };
            });

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser().RequireClaim(SmaClaims.Subject).Build());

        return services;
    }

    /// <summary>
    /// Category of the framework middleware that, on .NET 8, logs every exception at Error ("An unhandled exception has
    /// occurred") before any <see cref="IExceptionHandler"/> runs, including expected 4xx validation failures.
    /// </summary>
    public const string FrameworkExceptionHandlerLogCategory = "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware";

    /// <summary>
    /// Exception handler + ProblemDetails off; consistent ApiResponse errors. <see cref="ApiExceptionHandler"/> is the single
    /// place request exceptions are logged (5xx at Error with the exception, 4xx at Information without a stack trace), so the
    /// framework's duplicate Error entry is filtered out; otherwise every rejected request would page as an error.
    /// </summary>
    public static IServiceCollection AddSmaApiErrors(this IServiceCollection services)
    {
        services.AddExceptionHandler<ApiExceptionHandler>();
        services.AddProblemDetails();
        services.AddLogging(logging => logging.AddFilter(FrameworkExceptionHandlerLogCategory, LogLevel.None));
        return services;
    }

    /// <summary>Standard pipeline head: errors → correlation → security headers. Call before auth/routing.</summary>
    public static IApplicationBuilder UseSmaPipelineHead(this IApplicationBuilder app)
    {
        app.UseExceptionHandler();
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseMiddleware<SecurityHeadersMiddleware>();
        return app;
    }
}
