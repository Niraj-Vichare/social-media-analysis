using System.Security.Cryptography;
using Enterprise.CommentService.Api;
using Enterprise.CommentService.Domain;
using Enterprise.CommentService.Messaging;
using Enterprise.CommentService.Persistence;
using Enterprise.Shared.Web.Api;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Enterprise.CommentService.Tests.Api;

/// <summary>
/// Hosts the real comment-service pipeline (auth, error envelope, validation, controllers) in the <c>Testing</c> environment.
/// JWTs are validated against an in-memory RSA key instead of the creator-service JWKS; the Kafka consumer is removed and the
/// repositories are replaced with in-memory fakes, so no external dependency is needed.
/// </summary>
public sealed class CommentServiceApiFactory : WebApplicationFactory<Program>
{
    public const string Issuer = "social-media-analysis";
    public const string Audience = "sma-api";
    public const int TenantA = 1001;
    public const int TenantB = 1002;

    private readonly RsaSecurityKey _signingKey = new(RSA.Create(2048)) { KeyId = "test-key" };

    public FakeCommentReadRepository Comments { get; } = new();
    public FakeModerationRepository Moderation { get; }

    public CommentServiceApiFactory() => Moderation = new FakeModerationRepository(Comments);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=1;Database=unused;Username=unused");
        builder.UseSetting("Auth:Authority", "https://issuer.test");
        builder.UseSetting("Kafka:BootstrapServers", "127.0.0.1:1");

        builder.ConfigureTestServices(services =>
        {
            // No Kafka consumer in API tests (keep the other hosted services, e.g. the web host itself).
            foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService)
                                                  && d.ImplementationType == typeof(EnrichedCommentConsumer)).ToList())
                services.Remove(d);
            services.RemoveAll<ICommentReadRepository>();
            services.RemoveAll<IModerationRepository>();
            services.AddSingleton<ICommentReadRepository>(Comments);
            services.AddSingleton<IModerationRepository>(Moderation);

            // Static OIDC configuration: validate against the test key, never fetch JWKS over the network.
            services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
            {
                var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
                configuration.SigningKeys.Add(_signingKey);
                o.Configuration = configuration;
            });
        });
    }

    /// <summary>Issues an RS256 access token shaped like creator-service's (TARGET_SPEC §2).</summary>
    public string Token(int creatorId, string? audience = Audience, DateTime? expires = null, SecurityKey? key = null)
    {
        var now = DateTime.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            IssuedAt = (expires ?? now.AddMinutes(15)) < now ? now.AddHours(-2) : now,
            NotBefore = (expires ?? now.AddMinutes(15)) < now ? now.AddHours(-2) : now,
            Expires = expires ?? now.AddMinutes(15),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = creatorId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["sid"] = Guid.NewGuid().ToString(),
                ["jti"] = Guid.NewGuid().ToString(),
            },
            SigningCredentials = new SigningCredentials(key ?? _signingKey, SecurityAlgorithms.RsaSha256),
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}

/// <summary>In-memory <see cref="ICommentReadRepository"/> that honours the tenant filter like the SQL does.</summary>
public sealed class FakeCommentReadRepository : ICommentReadRepository
{
    private readonly List<(int CreatorId, CommentDetailDto Comment)> _rows = [];

    /// <summary>Adds a comment once (idempotent, because the factory is shared by all tests of a class).</summary>
    public void Add(int creatorId, string commentId, bool isSpam = false)
    {
        if (_rows.Any(r => r.Comment.CommentId == commentId)) return;
        _rows.Add((creatorId, new CommentDetailDto
        {
            CommentId = commentId, PostId = "p1", Username = "user", Text = "text", Language = "en", ContentLabel = "positive",
            ContentTier = "tier1", ModerationStatus = ModerationStatuses.Pending, IsSpam = isSpam,
            SignalScores = new Dictionary<string, double>(), TriggeredSignals = [], DegradedServices = [],
        }));
    }

    /// <summary>Sets the moderation status of a comment owned by <paramref name="creatorId"/>; false when missing or foreign.</summary>
    public bool TrySetStatus(int creatorId, string commentId, string status)
    {
        var index = _rows.FindIndex(r => r.CreatorId == creatorId && r.Comment.CommentId == commentId);
        if (index < 0) return false;
        _rows[index] = (creatorId, _rows[index].Comment with { ModerationStatus = status });
        return true;
    }

    public Task<PagedResult<CommentDto>> GetCommentsAsync(int creatorId, CommentFilter filter, CancellationToken ct) =>
        Task.FromResult(Page(_rows.Where(r => r.CreatorId == creatorId).Select(r => (CommentDto)r.Comment), filter.Paging));

    public Task<CommentDetailDto?> GetCommentAsync(int creatorId, string commentId, CancellationToken ct) =>
        Task.FromResult(_rows.Where(r => r.CreatorId == creatorId && r.Comment.CommentId == commentId).Select(r => r.Comment).FirstOrDefault());

    public Task<PagedResult<CommentDto>> GetSpamFeedAsync(int creatorId, Paging paging, CancellationToken ct) =>
        Task.FromResult(Page(_rows.Where(r => r.CreatorId == creatorId && r.Comment.IsSpam).Select(r => (CommentDto)r.Comment), paging));

    public Task<AnalyticsOverviewDto> GetOverviewAsync(int creatorId, TimeWindow window, CancellationToken ct) =>
        Task.FromResult(new AnalyticsOverviewDto
        {
            TotalComments = _rows.Count(r => r.CreatorId == creatorId),
            SpamComments = _rows.Count(r => r.CreatorId == creatorId && r.Comment.IsSpam),
            Languages = [], Labels = [],
        });

    public Task<IReadOnlyList<TimeseriesPointDto>> GetTimeseriesAsync(int creatorId, TimeWindow window, string timeZone, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<TimeseriesPointDto>>([new TimeseriesPointDto(new DateTimeOffset(window.FromUtc.Date, TimeSpan.Zero), 0, 0)]);

    private static PagedResult<CommentDto> Page(IEnumerable<CommentDto> source, Paging paging)
    {
        var all = source.ToList();
        return new PagedResult<CommentDto>
        {
            Items = all.Skip(paging.Offset).Take(paging.PageSize).ToList(), Page = paging.Page, PageSize = paging.PageSize, TotalCount = all.Count,
        };
    }
}

/// <summary>In-memory <see cref="IModerationRepository"/> applying <see cref="ModerationDecisionPolicy"/> like the SQL implementation.</summary>
public sealed class FakeModerationRepository(FakeCommentReadRepository comments) : IModerationRepository
{
    public Task<bool> DecideCommentAsync(int creatorId, string commentId, string status, string? note, CancellationToken ct) =>
        Task.FromResult(comments.TrySetStatus(creatorId, commentId, status));

    private readonly Dictionary<long, (int CreatorId, ModerationItemDto Item)> _items = [];

    public void Add(int creatorId, long queueId) => _items[queueId] = (creatorId, new ModerationItemDto
    {
        QueueId = queueId, CommentId = $"c{queueId}", PostId = "p1", Username = "user", Text = "text",
        Reason = QueueReasons.SpamScoreUncertain, Status = ModerationStatuses.Pending,
    });

    public Task<PagedResult<ModerationItemDto>> GetQueueAsync(int creatorId, Paging paging, string status, CancellationToken ct)
    {
        var items = _items.Values.Where(v => v.CreatorId == creatorId && v.Item.Status == status).Select(v => v.Item).ToList();
        return Task.FromResult(new PagedResult<ModerationItemDto> { Items = items, Page = paging.Page, PageSize = paging.PageSize, TotalCount = items.Count });
    }

    public Task<ModerationItemDto?> ApplyDecisionAsync(int creatorId, long queueId, string status, string? note, CancellationToken ct)
    {
        if (!_items.TryGetValue(queueId, out var entry) || entry.CreatorId != creatorId) return Task.FromResult<ModerationItemDto?>(null);
        var outcome = ModerationDecisionPolicy.Evaluate(entry.Item.Status, entry.Item.Note, status, note);
        if (!outcome.IsNoOp)
        {
            entry.Item = entry.Item with { Status = outcome.Status, Note = outcome.Note, ReviewedBy = creatorId, ReviewedAt = DateTimeOffset.UtcNow };
            _items[queueId] = entry;
        }
        return Task.FromResult<ModerationItemDto?>(entry.Item);
    }
}
