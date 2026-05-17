namespace Enterprise.SpamFilterDetection.Models
{
    public class SpamResult
    {
        public string CommentId { get; set; }
        public float SpamScore { get; set; }
        public bool IsSpam { get; set; }
        public Dictionary<string, float> SignalScores { get; set; }
        public List<string> TriggeredSignals { get; set; }
    }
}
