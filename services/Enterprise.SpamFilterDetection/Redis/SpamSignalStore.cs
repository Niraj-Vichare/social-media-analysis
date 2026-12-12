using StackExchange.Redis;

namespace Enterprise.SpamFilterDetection.Redis;

/// <summary>Redis key names. spam-detection owns the <c>spam:*</c> namespace (TARGET_SPEC §1).</summary>
public static class SpamRedisKeys
{
    public const string Prefix = "spam:";

    /// <summary>
    /// Sorted set of the user's recent comment ids. Built by concatenation — user input is never used as a format
    /// string (audit X-18/BE-S-27). Keyed by the stable user id, not the changeable username.
    /// </summary>
    public static string Velocity(string userId) => Prefix + "velocity:" + userId;

    /// <summary>Set of comment ids seen with this normalized-text hash (idempotency for retries).</summary>
    public static string DuplicateComments(string textHash) => Prefix + "dup:" + textHash + ":comments";

    /// <summary>Hash user id → number of distinct comments with this text.</summary>
    public static string DuplicateUsers(string textHash) => Prefix + "dup:" + textHash + ":users";
}

/// <summary>Counts for one normalized text inside the duplicate window.</summary>
/// <param name="SameUserCount">Distinct comments with this text by the current user (including this one).</param>
/// <param name="DistinctUsers">Distinct users who posted this text.</param>
public readonly record struct DuplicateCounts(long SameUserCount, long DistinctUsers);

/// <summary>Stateful counters behind the velocity and duplicate signals. Every operation is atomic on the server.</summary>
public interface ISpamSignalStore
{
    /// <summary>Records <paramref name="commentId"/> for the user and returns how many comments fall in the window.
    /// Re-recording the same comment id (a retry) does not inflate the count.</summary>
    Task<long> RecordVelocityAsync(string userId, string commentId, DateTimeOffset now, TimeSpan window);

    /// <summary>Records that <paramref name="userId"/> posted <paramref name="commentId"/> with text hash
    /// <paramref name="textHash"/> and returns the counts. Idempotent per comment id.</summary>
    Task<DuplicateCounts> RecordTextAsync(string textHash, string userId, string commentId, TimeSpan window);
}

/// <summary>
/// Redis implementation using Lua scripts so each update + read is one atomic step (audit BE-S-31; previously four
/// separate, racing calls). Scripts are sent with EVALSHA after the first call (StackExchange.Redis caches them).
/// </summary>
public sealed class RedisSpamSignalStore(IConnectionMultiplexer redis) : ISpamSignalStore
{
    // KEYS[1]=zset; ARGV: now_ms, member, window_start_ms, ttl_ms
    private const string VelocityScript = """
        redis.call('ZADD', KEYS[1], ARGV[1], ARGV[2])
        redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', '(' .. ARGV[3])
        local count = redis.call('ZCARD', KEYS[1])
        redis.call('PEXPIRE', KEYS[1], ARGV[4])
        return count
        """;

    // KEYS[1]=comment-id set, KEYS[2]=user→count hash; ARGV: comment_id, user_id, ttl_ms
    private const string DuplicateScript = """
        if redis.call('SADD', KEYS[1], ARGV[1]) == 1 then
          redis.call('HINCRBY', KEYS[2], ARGV[2], 1)
        end
        redis.call('PEXPIRE', KEYS[1], ARGV[3])
        redis.call('PEXPIRE', KEYS[2], ARGV[3])
        local same = tonumber(redis.call('HGET', KEYS[2], ARGV[2]) or '0')
        local users = redis.call('HLEN', KEYS[2])
        return { same, users }
        """;

    public async Task<long> RecordVelocityAsync(string userId, string commentId, DateTimeOffset now, TimeSpan window)
    {
        var nowMs = now.ToUnixTimeMilliseconds();
        var windowMs = (long)window.TotalMilliseconds;
        var result = await redis.GetDatabase().ScriptEvaluateAsync(VelocityScript,
            [SpamRedisKeys.Velocity(userId)],
            [nowMs, commentId, nowMs - windowMs, windowMs]);
        return (long)result;
    }

    public async Task<DuplicateCounts> RecordTextAsync(string textHash, string userId, string commentId, TimeSpan window)
    {
        var result = await redis.GetDatabase().ScriptEvaluateAsync(DuplicateScript,
            [SpamRedisKeys.DuplicateComments(textHash), SpamRedisKeys.DuplicateUsers(textHash)],
            [commentId, userId, (long)window.TotalMilliseconds]);
        var values = (RedisResult[])result!;
        return new DuplicateCounts((long)values[0], (long)values[1]);
    }
}
