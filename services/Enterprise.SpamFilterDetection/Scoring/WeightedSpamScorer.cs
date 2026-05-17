using Enterprise.SpamFilterDetection.Configuration;
using Enterprise.SpamFilterDetection.Models;
using Enterprise.SpamFilterDetection.Signals;
using Microsoft.Extensions.Options;

namespace Enterprise.SpamFilterDetection.Scoring
{
    public class WeightedSpamScorer : ISpamScorer
    {
        private readonly IEnumerable<ISpamSignal> _signals;
        private readonly SignalWeightsConfig signalWeightsConfig;

        private const float SpamThreshold = 0.7f;
        private const float SignalTriggerThreshold = 0.5f;

        public WeightedSpamScorer(
            IEnumerable<ISpamSignal> signals,
            IOptions<SignalWeightsConfig> weightConfig)
        {
            _signals = signals;
            signalWeightsConfig = weightConfig.Value;
        }

        public async Task<SpamResult> ScoreAsync(CommentContext context)
        {
            var signalScores = new Dictionary<string, float>();
            var triggerSignals = new List<string>();

            // 1. Evaluate all signals concurrently
            var tasks = _signals.Select(async signal =>
            {
                var score = await signal.EvaluateScore(context);
                return (signal.Name, score);
            });

            var results = await Task.WhenAll(tasks);

            // 2. Store scores + detect triggered signals
            foreach (var (name, score) in results)
            {
                signalScores[name] = score;

                if (score >= SignalTriggerThreshold)
                {
                    triggerSignals.Add(name);
                }
            }

            // 3. Compute weighted average
            var weightedSum = 0f;
            var totalWeight = 0f;

            foreach (var signal in _signals)
            {
                var weight = signalWeightsConfig.GetWeight(signal.Name);

                totalWeight += weight;
                weightedSum += signalScores[signal.Name] * weight;
            }

            var finalScore = totalWeight > 0
                ? weightedSum / totalWeight
                : 0f;

            return new SpamResult
            {
                CommentId = context.CommentId,
                SpamScore = finalScore,
                IsSpam = finalScore >= SpamThreshold,
                SignalScores = signalScores,
                TriggeredSignals = triggerSignals
            };
        }
    }
}