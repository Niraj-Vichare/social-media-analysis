namespace Enterprise.CreatorService.Configuration;

/// <summary>
/// Fixed identity policy from TARGET_SPEC §2. These are security decisions, not operator knobs, so they are
/// constants rather than configuration (a misconfiguration could silently weaken them).
/// </summary>
public static class AuthPolicy
{
    /// <summary>Access-token (JWT) lifetime.</summary>
    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(15);

    /// <summary>Absolute lifetime of a refresh-token family (session); carried forward unchanged on rotation.</summary>
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(14);

    /// <summary>A rotated refresh token may be presented once more within this window and receives the same successor.</summary>
    public static readonly TimeSpan ConcurrentRefreshGrace = TimeSpan.FromSeconds(10);

    /// <summary>Consecutive failed logins that lock the account.</summary>
    public const int MaxFailedLogins = 5;

    /// <summary>How long an account stays locked after <see cref="MaxFailedLogins"/> failures.</summary>
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    /// <summary>Issuer/audience defaults shared with every validator (TARGET_SPEC §2, §10).</summary>
    public const string DefaultIssuer = "social-media-analysis";

    /// <inheritdoc cref="DefaultIssuer"/>
    public const string DefaultAudience = "sma-api";
}

/// <summary>JWT signing key location (<c>Jwt:*</c>).</summary>
public sealed class JwtOptions
{
    /// <summary>Configuration section name.</summary>
    public const string Section = "Jwt";

    /// <summary>RSA private key (PKCS#8 or PKCS#1 PEM). The file is a secret and lives on a volume.</summary>
    public string PrivateKeyPath { get; set; } = "/keys/jwt-signing.pem";
}

/// <summary>Per-IP rate limiting of the anonymous auth endpoints (<c>RateLimiting:*</c>).</summary>
public sealed class RateLimitingOptions
{
    /// <summary>Configuration section name.</summary>
    public const string Section = "RateLimiting";

    /// <summary>Requests per minute per client IP on login, register and refresh (spec: 10).</summary>
    public int AuthPermitsPerMinute { get; set; } = 10;
}

/// <summary>Trusted reverse proxies whose X-Forwarded-For/Proto headers are honoured (<c>ReverseProxy:*</c>).</summary>
public sealed class ReverseProxyOptions
{
    /// <summary>Configuration section name.</summary>
    public const string Section = "ReverseProxy";

    /// <summary>CIDR ranges of the gateway. Empty = forwarded headers are ignored (rate limits then apply per proxy IP).</summary>
    public string[] KnownNetworks { get; set; } = [];
}

/// <summary>Instagram Graph API client settings (<c>InstagramApi:*</c>).</summary>
public sealed class InstagramApiOptions
{
    /// <summary>Configuration section name.</summary>
    public const string Section = "InstagramApi";

    /// <summary>Base URL of the Instagram Graph API.</summary>
    public string BaseUrl { get; set; } = "https://graph.instagram.com";

    /// <summary>Per-request timeout.</summary>
    public int TimeoutSeconds { get; set; } = 10;
}

/// <summary>Background refresh of long-lived Instagram tokens (<c>TokenRefresh:*</c>).</summary>
public sealed class TokenRefreshOptions
{
    /// <summary>Configuration section name.</summary>
    public const string Section = "TokenRefresh";

    /// <summary>Turns the background job off (tests, or when another replica is dedicated to it).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How often the job wakes up.</summary>
    public int IntervalMinutes { get; set; } = 30;

    /// <summary>Tokens expiring within this window are refreshed.</summary>
    public int RefreshWindowHours { get; set; } = 72;

    /// <summary>Maximum tokens claimed per run.</summary>
    public int BatchSize { get; set; } = 50;

    /// <summary>A claimed token is hidden from other replicas for this long (multi-instance safety).</summary>
    public int LeaseMinutes { get; set; } = 5;

    /// <summary>First retry delay after a transient failure; doubles per consecutive failure.</summary>
    public int BackoffBaseMinutes { get; set; } = 15;

    /// <summary>Upper bound of the retry delay.</summary>
    public int BackoffMaxHours { get; set; } = 12;
}
