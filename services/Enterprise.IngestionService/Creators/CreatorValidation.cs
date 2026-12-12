namespace Enterprise.IngestionService.Creators;

/// <summary>Result of asking creator-service whether an Instagram account belongs to an active creator.</summary>
public readonly record struct CreatorValidation(bool IsValid, int CreatorId)
{
    public static CreatorValidation Valid(int creatorId) => new(true, creatorId);
    public static readonly CreatorValidation Invalid = new(false, 0);
}

/// <summary>
/// Resolves the creator that owns an Instagram account (TARGET_SPEC §3, <c>ValidateCreator</c>).
/// Unknown/inactive accounts return <see cref="CreatorValidation.Invalid"/>; an unreachable or misbehaving
/// creator-service throws <see cref="CreatorServiceUnavailableException"/> so the webhook answers 5xx and Meta retries.
/// </summary>
public interface ICreatorValidator
{
    Task<CreatorValidation> ValidateAsync(string instagramAccountId, CancellationToken ct);
}

/// <summary>creator-service could not give a definitive answer (after retries). Never means "unknown creator".</summary>
public sealed class CreatorServiceUnavailableException(string message, Exception? inner = null) : Exception(message, inner);
