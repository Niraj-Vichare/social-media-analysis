using System.Collections.Concurrent;
using System.Text;
using Enterprise.IngestionService.Creators;
using Enterprise.IngestionService.Outbox;
using Enterprise.IngestionService.Persistence;
using Enterprise.IngestionService.Webhooks;
using Enterprise.Shared.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Enterprise.IngestionService.Tests;

/// <summary>Locates repo files (contracts/fixtures, db/migrations) from the test output directory.</summary>
internal static class RepoPaths
{
    public static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "contracts", "fixtures")))
                dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("Repo root (contracts/fixtures) not found.");
        }
    }

    public static string File(params string[] parts) => Path.Combine([Root, .. parts]);

    public static string Fixture(string name) => System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}

/// <summary>Fake creator-service: known accounts map to creator ids; can be switched to "down".</summary>
internal sealed class FakeCreatorValidator : ICreatorValidator
{
    public Dictionary<string, int> Creators { get; } = new() { ["17841405309211844"] = 1002 };
    public bool Down { get; set; }
    public int Calls;

    public Task<CreatorValidation> ValidateAsync(string instagramAccountId, CancellationToken ct)
    {
        Interlocked.Increment(ref Calls);
        if (Down) throw new CreatorServiceUnavailableException("down (test)");
        return Task.FromResult(Creators.TryGetValue(instagramAccountId, out var id) ? CreatorValidation.Valid(id) : CreatorValidation.Invalid);
    }
}

/// <summary>In-memory transactional store with the same dedupe semantics as the Postgres one.</summary>
internal sealed class InMemoryIngestionStore : IIngestionStore
{
    private readonly ConcurrentDictionary<string, byte> _received = new();
    public ConcurrentQueue<(string Topic, string Key, string Payload)> Outbox { get; } = new();

    public Task<bool> TryEnqueueAsync(RawCommentV1 message, string topic, CancellationToken ct)
    {
        if (!_received.TryAdd(message.CommentId, 0)) return Task.FromResult(false);
        Outbox.Enqueue((topic, message.CommentId, ContractJson.Serialize(message)));
        return Task.FromResult(true);
    }
}

/// <summary>Hosts the real Program in the Testing environment with fake creator-service and store.</summary>
internal sealed class IngestionApiFactory : WebApplicationFactory<Program>
{
    public const string AppSecret = "test-app-secret-0123456789abcdef";
    public const string VerifyToken = "test-verify-token-0123456789";

    public FakeCreatorValidator Creators { get; } = new();
    public InMemoryIngestionStore Store { get; } = new();
    public Dictionary<string, string?> Settings { get; } = new()
    {
        ["Meta:AppSecret"] = AppSecret,
        ["Meta:VerifyToken"] = VerifyToken,
        ["ConnectionStrings:Default"] = "Host=localhost;Database=unused;Username=unused",
        ["Webhook:MaxBodyBytes"] = "4096",
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        foreach (var (key, value) in Settings)
            builder.UseSetting(key, value);

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<ICreatorValidator>(Creators);
            services.AddSingleton<IIngestionStore>(Store);
            // No background publishing against a real database in API tests.
            var hosted = services.Single(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(OutboxPublisherService));
            services.Remove(hosted);
        });
    }

    public static HttpRequestMessage SignedPost(string body, string? secret = AppSecret, string? signatureOverride = null)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var request = new HttpRequestMessage(HttpMethod.Post, WebhookEndpoints.Route)
        {
            Content = new ByteArrayContent(bytes) { Headers = { { "Content-Type", "application/json" } } },
        };
        var signature = signatureOverride ?? (secret is null ? null : MetaWebhookSecurity.ComputeSignatureHeader(bytes, secret));
        if (signature is not null) request.Headers.Add(MetaWebhookSecurity.SignatureHeader, signature);
        return request;
    }
}
