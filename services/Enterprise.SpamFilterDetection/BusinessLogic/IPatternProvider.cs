using Enterprise.SpamFilterDetection.Models;

namespace Enterprise.SpamFilterDetection.BusinessLogic
{
    public interface IPatternProvider
    {
        Task<List<SpamPattern>> GetPatternsAsync();
    }
}
