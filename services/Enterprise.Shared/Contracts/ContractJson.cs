using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Enterprise.Shared.Contracts;

/// <summary>Serializer settings and validation helpers shared by every producer/consumer of the Kafka contracts.</summary>
public static partial class ContractJson
{
    /// <summary>
    /// Exact snake_case names via attributes; numbers are never read from strings (ids are strings by contract).
    /// Every schema field is [JsonRequired]: a missing is_spam/spam_score must never silently default to "not spam" (D5 safety).
    /// </summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        // Schemas declare additionalProperties:false; unknown fields mean a producer/consumer contract mismatch.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = false,
        Converters = { new UtcDateTimeOffsetConverter() },
    };

    [GeneratedRegex("^[0-9A-Za-z_-]{1,64}$")]
    private static partial Regex IdPattern();

    public static string Serialize<T>(T message) => JsonSerializer.Serialize(message, Options);

    /// <summary>Deserialize and validate. Throws <see cref="ContractViolationException"/> on any violation (permanent failure → DLQ).</summary>
    public static T Deserialize<T>(string json) where T : IValidatableContract
    {
        T? message;
        try
        {
            message = JsonSerializer.Deserialize<T>(json, Options);
        }
        catch (JsonException ex)
        {
            throw new ContractViolationException($"Malformed {typeof(T).Name}: {ex.Message}", ex);
        }

        if (message is null)
            throw new ContractViolationException($"Empty {typeof(T).Name} payload");

        var errors = message.Validate();
        if (errors.Count > 0)
            throw new ContractViolationException($"Invalid {typeof(T).Name}: {string.Join("; ", errors)}");

        return message;
    }

    internal static void RequireId(List<string> errors, string field, string? value)
    {
        if (value is null || !IdPattern().IsMatch(value))
            errors.Add($"{field} must match ^[0-9A-Za-z_-]{{1,64}}$");
    }

    internal static void RequireUtc(List<string> errors, string field, DateTimeOffset value)
    {
        if (value == default) errors.Add($"{field} is required");
        else if (value.Offset != TimeSpan.Zero) errors.Add($"{field} must be UTC");
    }

    internal static void RequireRange(List<string> errors, string field, double value, double min = 0, double max = 1)
    {
        if (double.IsNaN(value) || value < min || value > max) errors.Add($"{field} must be within [{min},{max}]");
    }

    internal static void RequireLength(List<string> errors, string field, string? value, int min, int max)
    {
        if (value is null || value.Length < min || value.Length > max) errors.Add($"{field} length must be {min}..{max}");
    }
}

public interface IValidatableContract
{
    IReadOnlyList<string> Validate();
}

/// <summary>A message that can never be processed successfully (do not retry; dead-letter it).</summary>
public sealed class ContractViolationException : Exception
{
    public ContractViolationException(string message, Exception? inner = null) : base(message, inner) { }
}
