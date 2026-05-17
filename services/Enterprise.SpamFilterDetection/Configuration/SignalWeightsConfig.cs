using Enterprise.SpamFilterDetection.Signals;

namespace Enterprise.SpamFilterDetection.Configuration
{
    public class SignalWeightsConfig
    {
        public float KeywordSignal { get; set; } = 0.35f;
        public float VelocitySignal { get; set; } = 0.30f;
        //public float AccountAgeSignal { get; set; } = 0.20f;
        public float DuplicateHashSignal { get; set; } = 0.20f;
        public float UsernamePatternSignal { get; set; } = 0.15f;

        /// <summary>
        /// Returns the configured weight for a signal by its name.
        /// Falls back to 0 for unknown signals so new signals added at
        /// runtime don't skew the aggregate until a weight is configured.
        /// </summary>
        public float GetWeight(string signalName) => signalName switch
        {
            "KeywordSignal" => KeywordSignal,
            "VelocitySignal" => VelocitySignal,
            //"AccountAgeSignal" => AccountAgeSignal,
            "DuplicateHashSignal" => DuplicateHashSignal,
            "UsernamePatternSignal" => UsernamePatternSignal,
            _ => 0f
        };
    }
}
