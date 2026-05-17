using Enterprise.SpamFilterDetection.Models;

namespace Enterprise.SpamFilterDetection.Repositories
{
    public class SpamPatternRepository : ISpamPatternRepository
    {
        private readonly List<SpamPattern> _spamPatterns =
            new()
            {
                new SpamPattern
                {
                    Id = 1,
                    Pattern = @"\bfollow\s*(me|back|for\s*follow)\b",
                    Description = "Follow-for-follow spam",
                    IsActive = true
                },

                new SpamPattern
                {
                    Id = 2,
                    Pattern = @"\bdm\s*(me|for|to)\b",
                    Description = "Direct message solicitation spam",
                    IsActive = true
                },

                new SpamPattern
                {
                    Id = 3,
                    Pattern = @"\blink\s*in\s*(my\s*)?bio\b",
                    Description = "Link in bio redirect spam",
                    IsActive = true
                },

                new SpamPattern
                {
                    Id = 4,
                    Pattern = @"\bfree\s*(followers|likes|gift)\b",
                    Description = "Fake free engagement spam",
                    IsActive = true
                },

                new SpamPattern
                {
                    Id = 5,
                    Pattern = @"\bpromo\b",
                    Description = "Promotional spam keyword",
                    IsActive = true
                },

                new SpamPattern
                {
                    Id = 6,
                    Pattern = @"\$\d+\s*(a\s*day|per\s*day|daily)\b",
                    Description = "Money scam spam",
                    IsActive = true
                },

                new SpamPattern
                {
                    Id = 7,
                    Pattern = @"[!]{3,}",
                    Description = "Excessive punctuation spam",
                    IsActive = true
                },

                new SpamPattern
                {
                    Id = 8,
                    Pattern = @"[A-Z]{8,}",
                    Description = "Aggressive uppercase shouting",
                    IsActive = true
                },

                new SpamPattern
                {
                    Id = 9,
                    Pattern = @"(.)\1{4,}",
                    Description = "Repeated character spam",
                    IsActive = true
                },

                new SpamPattern
                {
                    Id = 10,
                    Pattern = @"\bcrypto\s*(giveaway|airdrop)\b",
                    Description = "Crypto scam spam",
                    IsActive = true
                }
            };


        public Task<bool> AddSpamPatternAsync(SpamPattern pattern)
        {
            _spamPatterns.Add(pattern);
            return Task.FromResult(true);
        }

        public async Task<List<SpamPattern>> GetActiveSpamPatternsAsync()
        {
            return _spamPatterns.Where(x => x.IsActive).ToList();
        }
    }
}
