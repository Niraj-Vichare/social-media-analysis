using Enterprise.SpamFilterDetection.Models;
using StackExchange.Redis;
using System.Text.Json;

namespace Enterprise.SpamFilterDetection.Redis
{
    public class CacheService:ICacheService
    {
        private readonly IDatabase _db;
        private readonly IConnectionMultiplexer _redis;
        public CacheService(IConnectionMultiplexer redis)
        {
            _redis = redis;
            _db = _redis.GetDatabase(1);
        }

        #region Spam Detection Patterns Cache Methods

        public async Task AddToSortedSetAsync(string key, string member, double score)
        {
            await _db.SortedSetAddAsync(key, member, score);
        }

        public Task<long> GetSortedSetCountAsync(string key)
        {
            return _db.SortedSetLengthAsync(key);
        }

        public async Task RemoveRangeByScoreAsync(string key, double start, double stop)
        {
            await _db.SortedSetRemoveRangeByScoreAsync(key, start, stop);
        }

        public async Task SetExpiryAsync(string key, TimeSpan expiry)
        {
            await _db.KeyExpireAsync(key, expiry);
        }

        public async Task<List<SpamPattern>> GetPatternsAsync(string key)
        {
            var json = await _db.StringGetAsync(key);
            if (json.IsNullOrEmpty)
                return null;
            return JsonSerializer.Deserialize<List<SpamPattern>>(json);
        }

        public async Task SetPatternsAsync(string key, List<SpamPattern> patterns, TimeSpan expiry)
        {
            var json = JsonSerializer.Serialize(patterns);
            await _db.StringSetAsync(key,json,expiry);
        }



        public async Task<bool> HasPatternsAsync(string key, string value)
        {
            return await _db.SetContainsAsync(key, value);
        }

        #endregion
    }
}
