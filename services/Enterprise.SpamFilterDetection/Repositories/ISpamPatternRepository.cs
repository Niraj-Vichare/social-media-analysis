using Enterprise.SpamFilterDetection.Models;

namespace Enterprise.SpamFilterDetection.Repositories
{
    public interface ISpamPatternRepository
    {
        public Task<List<SpamPattern>> GetActiveSpamPatternsAsync();
        public Task<bool> AddSpamPatternAsync(SpamPattern pattern);

    }
}
