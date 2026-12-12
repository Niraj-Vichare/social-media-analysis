using System.Globalization;
using System.Threading.RateLimiting;
using Enterprise.CreatorService.Accounts;
using Enterprise.CreatorService.Data;
using Enterprise.CreatorService.Endpoints;
using Enterprise.CreatorService.Instagram;
using Enterprise.CreatorService.Security;
using Enterprise.CreatorService.Sessions;
using Enterprise.Shared.Web.Api;
using Enterprise.Shared.Web.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Enterprise.CreatorService.Configuration;

/// <summary>Composition root helpers for the creator service.</summary>
public static class CreatorServiceRegistration
{
    /// <summary>Upper bound for request bodies (all REST payloads are small JSON).</summary>
    public const long MaxRequestBodyBytes = 64 * 1024;

    /// <summary>Default Data Protection key directory (TARGET_SPEC §10).</summary>
    public const string DefaultDataProtectionKeysPath = "/keys/dataprotection";

    /// <summary>Name of the configured CORS policy.</summary>
    public const string CorsPolicy = "sma-cors";

    /// <summary>Registers application services, persistence, Data Protection, rate limiting, health checks and gRPC.</summary>
    public static IServiceCollection AddCreatorService(this IServiceCollection services, IConfiguration config, SigningKeyProvider signingKey)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(signingKey);
        services.AddSingleton(TokenSettings.From(config));
        services.AddSingleton<AccessTokenIssuer>();
        services.AddSingleton<CreatorPasswordHasher>();
        services.AddSingleton<PasswordPolicy>();
        services.AddSingleton<RefreshCookie>();
        services.AddSingleton<InstagramTokenProtector>();
        services.AddSingleton<SessionService>();
        services.AddScoped<AuthService>();
        services.AddScoped<AccountService>();
        services.AddScoped<InstagramConnectionService>();
        services.AddScoped<InstagramTokenRefresher>();

        services.Configure<RateLimitingOptions>(config.GetSection(RateLimitingOptions.Section));
        services.Configure<TokenRefreshOptions>(config.GetSection(TokenRefreshOptions.Section));
        services.Configure<InstagramApiOptions>(config.GetSection(InstagramApiOptions.Section));

        services.AddCreatorDatabase(config);
        services.AddCreatorDataProtection(config);
        services.AddInstagramClient();
        services.AddHostedService<TokenRefreshBackgroundService>();
        services.AddAuthRateLimiting();
        services.AddSessionBoundBearerEvents();
        services.AddReverseProxySupport(config);
        services.AddConfiguredCors(config);

        services.AddHealthChecks().AddCheck<PostgresHealthCheck>("postgres", tags: ["ready"]);
        services.AddGrpc(o =>
        {
            o.EnableDetailedErrors = false;
            o.MaxReceiveMessageSize = (int)MaxRequestBodyBytes;
        });
        // Malformed JSON bodies throw BadHttpRequestException so the shared handler renders the 400 envelope.
        services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
        return services;
    }

    private static void AddCreatorDataProtection(this IServiceCollection services, IConfiguration config)
    {
        var path = config["DataProtection:KeysPath"];
        if (string.IsNullOrWhiteSpace(path))
            path = DefaultDataProtectionKeysPath;

        if (!Directory.Exists(path))
        {
            if (OperatingSystem.IsWindows())
                Directory.CreateDirectory(path);
            else
                Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        services.AddDataProtection()
            .SetApplicationName("sma-creator-service")
            .PersistKeysToFileSystem(new DirectoryInfo(path));
    }

    private static void AddInstagramClient(this IServiceCollection services)
    {
        services.AddHttpClient<InstagramTokenClient>((sp, http) =>
            {
                var options = sp.GetRequiredService<IOptions<InstagramApiOptions>>().Value;
                http.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
                http.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
            })
            // The refresh call carries the token in the query string (Instagram API constraint): remove the default
            // HttpClient logging handlers so request URIs are never logged (BE-S-19).
            .RemoveAllLoggers();
    }

    private static void AddAuthRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(AuthEndpoints.RateLimitPolicy, http =>
            {
                var permits = http.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value.AuthPermitsPerMinute;
                var partition = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetFixedWindowLimiter(partition, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = Math.Max(1, permits),
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true,
                });
            });
            o.OnRejected = async (context, ct) =>
            {
                var http = context.HttpContext;
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                await http.Response.WriteAsJsonAsync(ApiResponse<object>.Fail("Too many requests. Try again later.",
                    StatusCodes.Status429TooManyRequests, http.TraceIdentifier), ct);
            };
        });
    }

    /// <summary>
    /// Customises the shared JwtBearer registration for this service: access tokens are accepted only while their
    /// session (<c>sid</c>) is active, so logout/revocation takes effect here immediately (other services accept a
    /// token until it expires, ≤ 15 min). 401/403 use the standard envelope.
    /// </summary>
    private static void AddSessionBoundBearerEvents(this IServiceCollection services)
    {
        services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
        {
            o.Events ??= new JwtBearerEvents();
            var previousValidated = o.Events.OnTokenValidated;
            o.Events.OnTokenValidated = async context =>
            {
                await previousValidated(context);
                if (context.Result is not null)
                    return;

                var principal = context.Principal;
                if (!int.TryParse(principal?.FindFirst(SmaClaims.Subject)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var creatorId)
                    || !Guid.TryParse(principal?.FindFirst(SmaClaims.SessionId)?.Value, out var sessionId))
                {
                    context.Fail("Token lacks a valid sub/sid.");
                    return;
                }

                var services = context.HttpContext.RequestServices;
                var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
                if (!await services.GetRequiredService<IRefreshTokenStore>()
                        .IsSessionActiveAsync(creatorId, sessionId, now, context.HttpContext.RequestAborted))
                    context.Fail("Session is no longer active.");
            };
            o.Events.OnChallenge = async context =>
            {
                context.HandleResponse();
                var http = context.HttpContext;
                http.Response.StatusCode = StatusCodes.Status401Unauthorized;
                http.Response.Headers.WWWAuthenticate = "Bearer";
                await http.Response.WriteAsJsonAsync(ApiResponse<object>.Fail("Authentication required.",
                    StatusCodes.Status401Unauthorized, http.TraceIdentifier));
            };
            o.Events.OnForbidden = async context =>
            {
                var http = context.HttpContext;
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
                await http.Response.WriteAsJsonAsync(ApiResponse<object>.Fail("Forbidden.",
                    StatusCodes.Status403Forbidden, http.TraceIdentifier));
            };
        });
    }

    /// <summary>True when trusted proxy networks are configured, i.e. <c>UseForwardedHeaders</c> must run.</summary>
    public static bool HasReverseProxy(IConfiguration config) =>
        (config.GetSection(ReverseProxyOptions.Section).Get<ReverseProxyOptions>()?.KnownNetworks.Length ?? 0) > 0;

    private static void AddReverseProxySupport(this IServiceCollection services, IConfiguration config)
    {
        var networks = config.GetSection(ReverseProxyOptions.Section).Get<ReverseProxyOptions>()?.KnownNetworks ?? [];
        if (networks.Length == 0)
            return;

        // Without this, every client behind the gateway shares the gateway's IP for rate limiting.
        services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            o.ForwardLimit = 1;
            o.KnownProxies.Clear();
            o.KnownNetworks.Clear();
            foreach (var cidr in networks)
                o.KnownNetworks.Add(Microsoft.AspNetCore.HttpOverrides.IPNetwork.Parse(cidr));
        });
    }

    /// <summary>True when <c>Cors:AllowedOrigins</c> is non-empty (empty = CORS off, TARGET_SPEC §10).</summary>
    public static bool HasCors(IConfiguration config) => (config.GetSection("Cors:AllowedOrigins").Get<string[]>()?.Length ?? 0) > 0;

    private static void AddConfiguredCors(this IServiceCollection services, IConfiguration config)
    {
        var origins = config.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        if (origins.Length == 0)
            return;

        services.AddCors(o => o.AddPolicy(CorsPolicy, p => p
            .WithOrigins(origins)
            .WithMethods("GET", "POST", "PATCH", "DELETE")
            .WithHeaders("Authorization", "Content-Type", CsrfHeaderFilter.HeaderName, "X-Correlation-Id")
            .AllowCredentials()));
    }
}
