using Enterprise.SpamFilterDetection.Configuration;
using Enterprise.SpamFilterDetection.Models;
using Enterprise.SpamFilterDetection.Redis;
using Enterprise.SpamFilterDetection.Scoring;
using Enterprise.SpamFilterDetection.Signals;
using Grpc.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Enterprise.SpamFilterDetection.Tests;

/// <summary>Deterministic signal returning a fixed score, throwing, or hanging.</summary>
internal sealed class StubSignal(string name, Func<double> score) : ISpamSignal
{
    public string Name => name;
    public Task<double> EvaluateAsync(CommentContext context, CancellationToken ct) => Task.FromResult(score());

    public static StubSignal Fixed(string name, double s) => new(name, () => s);
    public static StubSignal Throwing(string name) => new(name, () => throw new InvalidOperationException("redis down (test)"));
}

internal sealed class HangingSignal(string name) : ISpamSignal
{
    public string Name => name;
    public async Task<double> EvaluateAsync(CommentContext context, CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct);
        return 1;
    }
}

/// <summary>Single-threaded in-memory equivalent of the Redis Lua scripts (same semantics, no expiry).</summary>
internal sealed class InMemorySpamSignalStore : ISpamSignalStore
{
    private readonly Dictionary<string, SortedDictionary<string, long>> _velocity = new();
    private readonly Dictionary<string, HashSet<string>> _dupComments = new();
    private readonly Dictionary<string, Dictionary<string, long>> _dupUsers = new();
    public List<string> Keys { get; } = [];
    public int TextCalls;

    public Task<long> RecordVelocityAsync(string userId, string commentId, DateTimeOffset now, TimeSpan window)
    {
        lock (this)
        {
            var key = SpamRedisKeys.Velocity(userId);
            Keys.Add(key);
            if (!_velocity.TryGetValue(key, out var set)) _velocity[key] = set = new();
            var nowMs = now.ToUnixTimeMilliseconds();
            set[commentId] = nowMs;
            foreach (var old in set.Where(kv => kv.Value < nowMs - (long)window.TotalMilliseconds).Select(kv => kv.Key).ToList())
                set.Remove(old);
            return Task.FromResult((long)set.Count);
        }
    }

    public Task<DuplicateCounts> RecordTextAsync(string textHash, string userId, string commentId, TimeSpan window)
    {
        lock (this)
        {
            TextCalls++;
            var ck = SpamRedisKeys.DuplicateComments(textHash);
            var uk = SpamRedisKeys.DuplicateUsers(textHash);
            if (!_dupComments.TryGetValue(ck, out var comments)) _dupComments[ck] = comments = [];
            if (!_dupUsers.TryGetValue(uk, out var users)) _dupUsers[uk] = users = new();
            if (comments.Add(commentId)) users[userId] = users.GetValueOrDefault(userId) + 1;
            return Task.FromResult(new DuplicateCounts(users.GetValueOrDefault(userId), users.Count));
        }
    }
}

/// <summary>Minimal ServerCallContext for calling the gRPC service class directly.</summary>
internal sealed class FakeServerCallContext(CancellationToken ct = default) : ServerCallContext
{
    private readonly Metadata _trailers = [];
    protected override string MethodCore => "/protos.spam.detection.v1.SpamFilterDetectionService/CheckComment";
    protected override string HostCore => "localhost";
    protected override string PeerCore => "ipv4:127.0.0.1:1";
    protected override DateTime DeadlineCore => DateTime.MaxValue;
    protected override Metadata RequestHeadersCore => [];
    protected override CancellationToken CancellationTokenCore => ct;
    protected override Metadata ResponseTrailersCore => _trailers;
    protected override Status StatusCore { get; set; }
    protected override WriteOptions? WriteOptionsCore { get; set; }
    protected override AuthContext AuthContextCore => new(null, new Dictionary<string, List<AuthProperty>>());
    protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options) => throw new NotSupportedException();
    protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
}

internal static class Scorers
{
    public static NoisyOrSpamScorer Create(IEnumerable<ISpamSignal> signals, SpamScoringOptions? options = null) =>
        new(signals, Options.Create(options ?? new SpamScoringOptions()), NullLogger<NoisyOrSpamScorer>.Instance);

    /// <summary>The production signal set over an in-memory store.</summary>
    public static (NoisyOrSpamScorer Scorer, InMemorySpamSignalStore Store) Production(TimeProvider? time = null)
    {
        var store = new InMemorySpamSignalStore();
        ISpamSignal[] signals =
        [
            new KeywordSignal(NullLogger<KeywordSignal>.Instance),
            new DuplicateHashSignal(store),
            new VelocitySignal(store, time ?? TimeProvider.System),
            new UsernamePatternSignal(),
        ];
        return (Create(signals), store);
    }

    public static CommentContext Comment(string text, string username = "travel_vibes", string userId = "10293847561", string? commentId = null) =>
        new(commentId ?? Guid.NewGuid().ToString("N"), text, username, userId);
}
