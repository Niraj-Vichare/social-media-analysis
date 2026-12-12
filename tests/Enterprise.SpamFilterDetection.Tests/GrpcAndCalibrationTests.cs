using System.Text.Json;
using Enterprise.SpamFilterDetection.Protos;
using Enterprise.SpamFilterDetection.Redis;
using Enterprise.SpamFilterDetection.Services;
using Grpc.Core;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using Testcontainers.Redis;
using Xunit;

namespace Enterprise.SpamFilterDetection.Tests;

/// <summary>gRPC status mapping and trailers (BE-S-32/35).</summary>
public sealed class GrpcServiceTests
{
    private static CheckCommentRequest Request(string text = "hello there") =>
        new() { CommentId = "17841400455970147", Comment = text, Username = "travel_vibes", UserId = "10293847561" };

    [Theory]
    [InlineData("", "u", "n")]
    [InlineData("c", "", "n")]
    [InlineData("c", "u", "")]
    public async Task InvalidRequest_IsInvalidArgument(string commentId, string userId, string username)
    {
        var sut = new SpamDetectionGrpcService(Scorers.Production().Scorer, NullLogger<SpamDetectionGrpcService>.Instance);
        var ex = await Assert.ThrowsAsync<RpcException>(() => sut.CheckComment(
            new CheckCommentRequest { CommentId = commentId, UserId = userId, Username = username, Comment = "x" }, new FakeServerCallContext()));
        Assert.Equal(StatusCode.InvalidArgument, ex.StatusCode);
    }

    [Fact]
    public async Task TooLongComment_IsInvalidArgument()
    {
        var sut = new SpamDetectionGrpcService(Scorers.Production().Scorer, NullLogger<SpamDetectionGrpcService>.Instance);
        var ex = await Assert.ThrowsAsync<RpcException>(() => sut.CheckComment(Request(new string('a', 5001)), new FakeServerCallContext()));
        Assert.Equal(StatusCode.InvalidArgument, ex.StatusCode);
    }

    [Fact]
    public async Task AllSignalsFailing_IsUnavailable()
    {
        var scorer = Scorers.Create([StubSignal.Throwing("KeywordSignal"), StubSignal.Throwing("VelocitySignal")]);
        var sut = new SpamDetectionGrpcService(scorer, NullLogger<SpamDetectionGrpcService>.Instance);
        var ex = await Assert.ThrowsAsync<RpcException>(() => sut.CheckComment(Request(), new FakeServerCallContext()));
        Assert.Equal(StatusCode.Unavailable, ex.StatusCode);
    }

    [Fact]
    public async Task PartialFailure_ReturnsOk_WithFailedSignalsTrailer()
    {
        var scorer = Scorers.Create([StubSignal.Fixed("KeywordSignal", 1.0), StubSignal.Throwing("VelocitySignal")]);
        var sut = new SpamDetectionGrpcService(scorer, NullLogger<SpamDetectionGrpcService>.Instance);
        var context = new FakeServerCallContext();

        var response = await sut.CheckComment(Request(), context);

        Assert.True(response.IsSpam);
        Assert.Equal(0.85f, response.SpamScore, 0.0001f);
        Assert.Equal("VelocitySignal", context.ResponseTrailers.GetValue(SpamDetectionGrpcService.FailedSignalsTrailer));
        Assert.False(response.SignalScores.ContainsKey("VelocitySignal"));
        Assert.Contains("KeywordSignal", response.TriggeredSignals);
    }

    [Fact]
    public async Task EmptyCommentText_IsAllowed()
    {
        var sut = new SpamDetectionGrpcService(Scorers.Production().Scorer, NullLogger<SpamDetectionGrpcService>.Instance);
        var response = await sut.CheckComment(Request(""), new FakeServerCallContext());
        Assert.False(response.IsSpam);
    }
}

/// <summary>
/// Calibration on a labelled synthetic set (ham from the demo CSV, spam templates from the synthetic dataset and the
/// golden fixtures). Each comment is scored fresh (no burst/duplicate state), i.e. text + username evidence only.
/// </summary>
public sealed class CalibrationTests
{
    public static TheoryData<string, string> Ham => new()
    {
        { "travel_vibes", "Absolutely stunning view! Where is this? 😍" },
        { "foodie_forever", "The colors in this photo are incredible 🌅" },
        { "daily_explore", "Been following you for 2 years and your content keeps getting better!" },
        { "city_frames", "This place looks so peaceful. Need a vacation ASAP 😩" },
        { "weekend_trails", "What camera settings did you use for this? Asking for my photography class" },
        { "recipe_share", "Following for more content like this. Absolutely love your style ❤️" },
        { "fashion_inspo", "This deserves way more likes. The algorithm is sleeping on you 😤" },
        { "diy_projects", "Came across your page from a friend's share. So glad I did!" },
        { "eco_living", "More people need to see this. Sharing on my story right now!" },
        { "mindful_moments", "Sent this to my mum and she wants to know if you do workshops 😄" },
        { "darwin_photos", "WONDERFUL composition, truly AMAZING work!!" },
        { "travel_vibe_287", "Loved this travel reel" },
        { "edwin_runs", "Bahut mast hai bhai" },
    };

    public static TheoryData<string, string> Spam => new()
    {
        { "win_free_iphone_now", "WIN a FREE iPhone!!! click the link in my bio" },
        { "travel_vibe_901", "Win free iPhone click bio" },
        { "travel_vibe_964", "Check DM for promotion" },
        { "travel_vibe_906", "Follow my page for growth" },
        { "crypto_king_8812", "Crypto giveaway!!! DM me to claim" },
        { "promo_girl", "Earn $500 a day from home, link in bio" },
        { "free_followers_2024", "free followers here, follow me back" },
    };

    [Theory]
    [MemberData(nameof(Ham))]
    public async Task Ham_IsBelowReviewThreshold(string username, string text)
    {
        var result = await Scorers.Production().Scorer.ScoreAsync(Scorers.Comment(text, username), CancellationToken.None);
        Assert.False(result.IsSpam);
        Assert.True(result.SpamScore < 0.40, $"ham scored {result.SpamScore:F3}");
    }

    [Theory]
    [MemberData(nameof(Spam))]
    public async Task Spam_IsFlagged(string username, string text)
    {
        var result = await Scorers.Production().Scorer.ScoreAsync(Scorers.Comment(text, username), CancellationToken.None);
        Assert.True(result.IsSpam, $"spam scored {result.SpamScore:F3}");
    }

    [Fact]
    public async Task GoldenEnrichedFixtures_AgreeWithScorerVerdict()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "contracts", "fixtures"))) dir = dir.Parent;
        Assert.NotNull(dir);

        foreach (var file in Directory.GetFiles(Path.Combine(dir.FullName, "contracts", "fixtures"), "*.valid*.json"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var root = doc.RootElement;
            if (!root.TryGetProperty("text", out var text) || !root.TryGetProperty("is_spam", out var isSpam)) continue;
            if (root.GetProperty("degraded_services").EnumerateArray().Any(e => e.GetString() == "spam")) continue;

            var result = await Scorers.Production().Scorer.ScoreAsync(
                Scorers.Comment(text.GetString()!, root.GetProperty("username").GetString()!), CancellationToken.None);
            Assert.Equal(isSpam.GetBoolean(), result.IsSpam);
        }
    }
}

/// <summary>Atomic Lua counters against a real Redis (BE-S-31). Requires Docker.</summary>
[Trait("Category", "Integration")]
public sealed class RedisSignalStoreIntegrationTests : IAsyncLifetime
{
    private readonly RedisContainer _redis = new RedisBuilder().WithImage("redis:7-alpine").Build();
    private ConnectionMultiplexer _mux = null!;

    public async Task InitializeAsync()
    {
        await _redis.StartAsync();
        _mux = await ConnectionMultiplexer.ConnectAsync(_redis.GetConnectionString());
    }

    public async Task DisposeAsync()
    {
        await _mux.DisposeAsync();
        await _redis.DisposeAsync();
    }

    [Fact]
    public async Task Velocity_ConcurrentRecords_AreAtomic()
    {
        var store = new RedisSpamSignalStore(_mux);
        var now = DateTimeOffset.UtcNow;

        var counts = await Task.WhenAll(Enumerable.Range(0, 50).Select(i =>
            store.RecordVelocityAsync("user-1", $"c{i}", now, TimeSpan.FromSeconds(60))));

        Assert.Equal(Enumerable.Range(1, 50).Select(i => (long)i), counts.Order());
        Assert.Equal(50, await store.RecordVelocityAsync("user-1", "c0", now, TimeSpan.FromSeconds(60))); // retry: no inflation
        Assert.True(await _mux.GetDatabase().KeyTimeToLiveAsync(SpamRedisKeys.Velocity("user-1")) > TimeSpan.Zero);
    }

    [Fact]
    public async Task Velocity_OldEntriesLeaveTheWindow()
    {
        var store = new RedisSpamSignalStore(_mux);
        var t0 = DateTimeOffset.UtcNow;
        await store.RecordVelocityAsync("user-2", "old", t0.AddSeconds(-120), TimeSpan.FromSeconds(60));
        Assert.Equal(1, await store.RecordVelocityAsync("user-2", "new", t0, TimeSpan.FromSeconds(60)));
    }

    [Fact]
    public async Task Duplicate_CountsPerUserAndDistinctUsers_Atomically()
    {
        var store = new RedisSpamSignalStore(_mux);
        var hash = new string('a', 64);

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(i =>
            store.RecordTextAsync(hash, $"u{i % 4}", $"c{i}", TimeSpan.FromHours(1))));

        var final = await store.RecordTextAsync(hash, "u0", "c0", TimeSpan.FromHours(1)); // retry
        Assert.Equal(new DuplicateCounts(5, 4), final);
        Assert.Equal(20, results.Length);
    }
}
