using Enterprise.SpamFilterDetection.Models;

namespace Enterprise.SpamFilterDetection.Scoring
{
    public interface ISpamScorer
    {
        Task<SpamResult> ScoreAsync(CommentContext context);
    }
}
