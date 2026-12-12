using Enterprise.SpamFilterDetection.Signals;
using Microsoft.Extensions.Options;

namespace Enterprise.SpamFilterDetection.Configuration;

/// <summary>
/// D5 noisy-OR settings (<c>SpamScoring:*</c>, TARGET_SPEC §8/§10). All values are validated at startup.
/// </summary>
/// <remarks>
/// Default cap rationale — a cap is the most a single signal can contribute on its own (score = cap when s = 1):
/// <list type="bullet">
/// <item><c>KeywordSignal 0.85</c>: explicit scam/solicitation phrases are the most precise evidence; a saturated
/// keyword signal alone clears the 0.70 spam threshold, a single phrase (s = 0.6 → 0.51) only reaches review.</item>
/// <item><c>DuplicateHashSignal 0.80</c>: the same user repeating the same text is a strong bot marker and may flag
/// on its own; cross-user copies are capped lower inside the signal (s ≤ 0.8 → 0.64) so popular phrases are not spam.</item>
/// <item><c>VelocitySignal 0.60</c>: bursts are suspicious but legitimate fans also reply quickly; never decisive alone.</item>
/// <item><c>UsernamePatternSignal 0.50</c>: usernames are weak, easily-mimicked evidence; only corroborates.</item>
/// <item><c>AccountAgeSignal 0.30</c>: reserved by the spec; the signal is not implemented (the gRPC request carries
/// no account-age data), so the cap is accepted but unused.</item>
/// </list>
/// </remarks>
public sealed class SpamScoringOptions
{
    public const string Section = "SpamScoring";

    /// <summary><c>is_spam = score ≥ SpamThreshold</c>.</summary>
    public double SpamThreshold { get; set; } = 0.70;

    /// <summary>A signal is reported in <c>triggered_signals</c> when its own score s_i ≥ this value.</summary>
    public double SignalTriggerThreshold { get; set; } = 0.5;

    /// <summary>Per-signal time budget; a slower signal is treated as failed (contributes 0).</summary>
    public int SignalTimeoutMs { get; set; } = 1000;

    /// <summary>Per-signal caps keyed by signal name (case-insensitive). Config entries override these defaults.</summary>
    public Dictionary<string, double> Caps { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["KeywordSignal"] = 0.85,
        ["DuplicateHashSignal"] = 0.80,
        ["VelocitySignal"] = 0.60,
        ["UsernamePatternSignal"] = 0.50,
        ["AccountAgeSignal"] = 0.30,
    };

    /// <summary>Returns the configured cap for <paramref name="signalName"/>, or 0 if none.</summary>
    public double CapFor(string signalName) => Caps.TryGetValue(signalName, out var cap) ? cap : 0;

    /// <summary>Range checks; returns human-readable errors (empty when valid).</summary>
    public IReadOnlyList<string> Validate(IEnumerable<string> registeredSignals)
    {
        var errors = new List<string>();
        if (!(SpamThreshold is > 0 and <= 1)) errors.Add("SpamScoring:SpamThreshold must be in (0,1].");
        if (!(SignalTriggerThreshold is > 0 and <= 1)) errors.Add("SpamScoring:SignalTriggerThreshold must be in (0,1].");
        if (SignalTimeoutMs <= 0) errors.Add("SpamScoring:SignalTimeoutMs must be > 0.");
        foreach (var (name, cap) in Caps)
        {
            if (double.IsNaN(cap) || cap < 0 || cap > 1) errors.Add($"SpamScoring:Caps:{name} must be in [0,1].");
        }
        foreach (var name in registeredSignals)
        {
            if (!Caps.ContainsKey(name)) errors.Add($"SpamScoring:Caps:{name} is missing.");
        }
        return errors;
    }
}

/// <summary>Startup validation of <see cref="SpamScoringOptions"/> against the registered signals (no silent 0 caps).</summary>
public sealed class SpamScoringOptionsValidator(IEnumerable<ISpamSignal> signals) : IValidateOptions<SpamScoringOptions>
{
    public ValidateOptionsResult Validate(string? name, SpamScoringOptions options)
    {
        var errors = options.Validate(signals.Select(s => s.Name));
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
