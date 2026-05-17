using Enterprise.SpamFilterDetection.Models;
using Enterprise.SpamFilterDetection.Redis;
using Enterprise.SpamFilterDetection.Repositories;
using Microsoft.Extensions.Caching.Memory;
using System.Runtime.Serialization;

namespace Enterprise.SpamFilterDetection.BusinessLogic
{
    public class PatternProvider : IPatternProvider
    {
        private readonly IMemoryCache memoryCache;
        private readonly ISpamPatternRepository spamPatternRepository;
        private readonly ICacheService cacheService;
        private const string PATTERNS_CACHE_KEY = "spam:patterns";
        public PatternProvider(IMemoryCache memoryCache,ICacheService cache,ISpamPatternRepository spamPatternRepository)
        {
            this.memoryCache = memoryCache;
            this.spamPatternRepository = spamPatternRepository;
            this.cacheService = cache;  
        }
        public async Task<List<SpamPattern>> GetPatternsAsync()
        {
            // Step 1 — memory cache
            if (memoryCache.TryGetValue(PATTERNS_CACHE_KEY, out List<SpamPattern> patterns))
                return patterns;

            // Step 2 — Redis cache
            var cachedPatterns = await cacheService.GetPatternsAsync(PATTERNS_CACHE_KEY);
            if (cachedPatterns != null)
            {
                memoryCache.Set(PATTERNS_CACHE_KEY, cachedPatterns, TimeSpan.FromMinutes(1));
                return cachedPatterns;
            }

            // Step 3 — Postgres
            var dbPatterns = await spamPatternRepository.GetActiveSpamPatternsAsync();
            await cacheService.SetPatternsAsync(PATTERNS_CACHE_KEY, dbPatterns, TimeSpan.FromMinutes(5));
            memoryCache.Set(PATTERNS_CACHE_KEY, dbPatterns, TimeSpan.FromMinutes(1));
            return dbPatterns;
        }
    }
}
