using System.Net.Mail;
using System.Text.RegularExpressions;
using Enterprise.CreatorService.Data;

namespace Enterprise.CreatorService.Accounts;

/// <summary>
/// Boundary validation (ENGINEERING_STANDARDS §5): length limits and allow-lists. Each method adds field errors to
/// <c>errors</c> (camelCase field names) and returns the normalised value, or null when invalid.
/// </summary>
public static partial class InputRules
{
    /// <summary>RFC 5321 practical maximum.</summary>
    public const int MaxEmailLength = 254;

    /// <summary>Matches the <c>display_name</c> CHECK constraint.</summary>
    public const int MaxDisplayNameLength = 100;

    /// <summary>Upper bound for a stored Instagram access token.</summary>
    public const int MaxInstagramTokenLength = 2048;

    /// <summary>Furthest accepted Instagram token expiry (long-lived tokens last 60 days).</summary>
    public static readonly TimeSpan MaxInstagramTokenLifetime = TimeSpan.FromDays(365);

    [GeneratedRegex("^[0-9]{1,32}$")]
    private static partial Regex InstagramUserIdPattern();

    [GeneratedRegex("^[A-Za-z0-9._]{1,30}$")]
    private static partial Regex InstagramUsernamePattern();

    /// <summary>Trims and validates an e-mail address (single address, no display name, ≤ 254 chars).</summary>
    public static string? Email(string? value, IDictionary<string, string[]> errors, string field = "email")
    {
        var email = value?.Trim();
        if (string.IsNullOrEmpty(email))
            return Fail(errors, field, "Email is required.");
        if (email.Length > MaxEmailLength)
            return Fail(errors, field, $"Email must be at most {MaxEmailLength} characters.");
        if (!MailAddress.TryCreate(email, out var parsed) || !string.Equals(parsed.Address, email, StringComparison.Ordinal)
            || email.Any(char.IsWhiteSpace))
            return Fail(errors, field, "Email is not a valid address.");
        return email;
    }

    /// <summary>Trims and validates a display name (1..100 chars, no control characters).</summary>
    public static string? DisplayName(string? value, IDictionary<string, string[]> errors, string field = "displayName")
    {
        var name = value?.Trim();
        if (string.IsNullOrEmpty(name))
            return Fail(errors, field, "Display name is required.");
        if (name.Length > MaxDisplayNameLength)
            return Fail(errors, field, $"Display name must be at most {MaxDisplayNameLength} characters.");
        if (name.Any(char.IsControl))
            return Fail(errors, field, "Display name contains invalid characters.");
        return name;
    }

    /// <summary>Validates the fields of an Instagram connection (shared by REST and gRPC).</summary>
    public static (string? UserId, string? Username, string? Token, DateTime? ExpiresAt, string? AccountType) Instagram(
        string? instagramUserId, string? username, string? accessToken, DateTimeOffset? expiresAt, string? accountType,
        DateTime now, IDictionary<string, string[]> errors)
    {
        var userId = instagramUserId?.Trim();
        if (string.IsNullOrEmpty(userId) || !InstagramUserIdPattern().IsMatch(userId))
            userId = Fail(errors, "instagramUserId", "Instagram user id must be 1-32 digits.");

        var handle = username?.Trim();
        if (string.IsNullOrEmpty(handle) || !InstagramUsernamePattern().IsMatch(handle))
            handle = Fail(errors, "username", "Username must be 1-30 letters, digits, '.' or '_'.");

        string? token = accessToken;
        if (string.IsNullOrEmpty(token) || token.Length > MaxInstagramTokenLength || token.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            token = Fail(errors, "accessToken", $"Access token is required (at most {MaxInstagramTokenLength} characters, no whitespace).");

        DateTime? expiry = expiresAt?.UtcDateTime;
        if (expiry is null || expiry <= now || expiry > now + MaxInstagramTokenLifetime)
        {
            errors["expiresAt"] = ["Expiry must be in the future and within 365 days."];
            expiry = null;
        }

        string? type = null;
        if (!string.IsNullOrWhiteSpace(accountType))
        {
            type = accountType.Trim().ToLowerInvariant();
            if (type is not ("business" or "creator"))
                type = Fail(errors, "accountType", "Account type must be 'business' or 'creator'.");
        }
        return (userId, handle, token, expiry, type);
    }

    private static string? Fail(IDictionary<string, string[]> errors, string field, string message)
    {
        errors[field] = [message];
        return null;
    }
}

/// <summary>Maps account rows to API DTOs.</summary>
public static class ProfileMapper
{
    /// <summary>Builds the profile, deriving the effective Instagram token status at <paramref name="now"/>.</summary>
    public static CreatorProfileDto ToDto(CreatorAccount account, DateTime now) => new(
        account.CreatorId,
        account.Email,
        account.DisplayName,
        AsUtc(account.CreatedAt),
        new InstagramStatusDto(account.InstagramUserId is not null, account.InstagramUsername, EffectiveTokenStatus(account, now)));

    /// <summary>
    /// <c>null</c> when not connected; <c>expired</c> when stored as valid but past expiry; <c>revoked</c> if the token row
    /// is missing; otherwise the stored status.
    /// </summary>
    public static string? EffectiveTokenStatus(CreatorAccount account, DateTime now)
    {
        if (account.InstagramUserId is null) return null;
        if (account.InstagramTokenStatus is null) return InstagramTokenStatus.Revoked;
        if (account.InstagramTokenStatus == InstagramTokenStatus.Valid && account.InstagramTokenExpiresAt <= now)
            return InstagramTokenStatus.Expired;
        return account.InstagramTokenStatus;
    }

    /// <summary>Treats a database timestamp as UTC.</summary>
    public static DateTimeOffset AsUtc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
