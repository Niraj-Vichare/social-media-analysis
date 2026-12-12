using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Enterprise.CreatorService.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace Enterprise.CreatorService.Tests.TestSupport;

/// <summary>
/// Hosts the real Program in the Testing environment with the in-memory store and a fake clock. Keys live in a
/// per-factory temp directory. The token refresh job is disabled.
/// </summary>
public class CreatorServiceFactory : WebApplicationFactory<Program>
{
    private readonly string _keyDir = Path.Combine(Path.GetTempPath(), "sma-creator-tests", Guid.NewGuid().ToString("N"));

    public InMemoryCreatorStore Store { get; } = new();
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);
    protected virtual int AuthPermitsPerMinute => 10_000;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=1;Database=unused;Username=unused");
        builder.UseSetting("Jwt:PrivateKeyPath", Path.Combine(_keyDir, "jwt-signing.pem"));
        builder.UseSetting("DataProtection:KeysPath", Path.Combine(_keyDir, "dataprotection"));
        builder.UseSetting("TokenRefresh:Enabled", "false");
        builder.UseSetting("Auth:RequireHttpsMetadata", "false");
        builder.UseSetting("RateLimiting:AuthPermitsPerMinute", AuthPermitsPerMinute.ToString());
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ICreatorAccountRepository>();
            services.RemoveAll<IRefreshTokenStore>();
            services.AddSingleton<ICreatorAccountRepository>(Store);
            services.AddSingleton<IRefreshTokenStore>(Store);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
        });
    }

    public HttpClient NewClient() => CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { Directory.Delete(_keyDir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Factory with a low auth rate limit.</summary>
public sealed class LowRateLimitFactory : CreatorServiceFactory
{
    protected override int AuthPermitsPerMinute => 3;
}

/// <summary>Request helpers for the auth flow (cookie and CSRF handled explicitly).</summary>
public static class AuthClient
{
    public const string Password = "Correct-Horse-42!";

    public static async Task<HttpResponseMessage> RegisterAsync(HttpClient c, string email, string password = Password, string name = "Test Creator") =>
        await c.PostAsJsonAsync("/api/auth/register", new { email, password, displayName = name });

    public static async Task<HttpResponseMessage> LoginAsync(HttpClient c, string email, string password = Password) =>
        await c.PostAsJsonAsync("/api/auth/login", new { email, password });

    public static async Task<LoginResult> RegisterAndLoginAsync(HttpClient c, string? email = null)
    {
        email ??= $"user{Guid.NewGuid():N}@example.com";
        (await RegisterAsync(c, email)).EnsureSuccessStatusCode();
        var login = await LoginAsync(c, email);
        login.EnsureSuccessStatusCode();
        return await LoginResult.FromAsync(login, email);
    }

    public static Task<HttpResponseMessage> PostWithCookieAsync(HttpClient c, string path, string? refreshCookie, bool csrf = true, string? bearer = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path);
        if (refreshCookie is not null) req.Headers.Add("Cookie", $"sma_refresh={refreshCookie}");
        if (csrf) req.Headers.Add("X-Requested-With", "sma-web");
        if (bearer is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return c.SendAsync(req);
    }

    public static Task<HttpResponseMessage> SendBearerAsync(HttpClient c, HttpMethod method, string path, string bearer, object? body = null)
    {
        var req = new HttpRequestMessage(method, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (body is not null) req.Content = JsonContent.Create(body);
        return c.SendAsync(req);
    }

    /// <summary>Extracts the sma_refresh value from Set-Cookie (null if absent or cleared).</summary>
    public static string? RefreshCookieValue(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var cookies)) return null;
        var c = cookies.FirstOrDefault(x => x.StartsWith("sma_refresh=", StringComparison.Ordinal));
        if (c is null) return null;
        var value = c["sma_refresh=".Length..].Split(';')[0];
        return value.Length == 0 ? null : value;
    }

    public static async Task<JsonElement> DataAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("data").Clone();
    }

    public static async Task<JsonElement> BodyAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }
}

public sealed record LoginResult(string Email, string AccessToken, string RefreshCookie, int CreatorId)
{
    public static async Task<LoginResult> FromAsync(HttpResponseMessage login, string email)
    {
        var data = await AuthClient.DataAsync(login);
        return new LoginResult(email, data.GetProperty("accessToken").GetString()!,
            AuthClient.RefreshCookieValue(login) ?? throw new InvalidOperationException("No refresh cookie"),
            data.GetProperty("creator").GetProperty("creatorId").GetInt32());
    }
}
