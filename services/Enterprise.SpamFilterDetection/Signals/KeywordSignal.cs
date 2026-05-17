using Enterprise.SpamFilterDetection.BusinessLogic;
using Enterprise.SpamFilterDetection.Models;
using System.Text.RegularExpressions;

namespace Enterprise.SpamFilterDetection.Signals
{
    public class KeywordSignal : ISpamSignal
    {
        public string Name => "KeywordSignal";
        private readonly IPatternProvider _patternProvider;
        public KeywordSignal(IPatternProvider patternProvider)
        {
            _patternProvider = patternProvider;
        }
        public async Task<float> EvaluateScore(CommentContext context)
        {
            var patterns = await _patternProvider.GetPatternsAsync();
            if(patterns== null || patterns.Count == 0)
                return 0.0f;

            var text = context.Comment.ToLower();
            var matches = 0;
            foreach (var pattern in patterns)
            {
                if (Regex.IsMatch(text,pattern.Pattern,RegexOptions.IgnoreCase))
                    matches++;
            }

            if(matches == 0)
                return 0.0f;
            if(matches == 1)
                return 0.3f;
            if (matches == 2)
                return 0.7f;
            else
                return 1.0f;

        }
    }
}
