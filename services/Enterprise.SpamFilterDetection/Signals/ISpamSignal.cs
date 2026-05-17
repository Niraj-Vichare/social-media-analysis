using Enterprise.SpamFilterDetection.Models;

namespace Enterprise.SpamFilterDetection.Signals
{
    public interface ISpamSignal
    {
        public string Name { get; }
        public Task<float> EvaluateScore(CommentContext context);
    }
}
