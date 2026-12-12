using System.Reflection;

namespace Enterprise.CreatorService.Security;

/// <summary>
/// Password rules from TARGET_SPEC §2: 12..128 characters, not on the embedded common-password list (case-insensitive),
/// not a single repeated character, and not equal to the account e-mail or its local part. Length is the primary
/// control (NIST SP 800-63B); no composition rules.
/// </summary>
public sealed class PasswordPolicy
{
    /// <summary>Minimum length.</summary>
    public const int MinLength = 12;

    /// <summary>Maximum length (also bounds PBKDF2 input size).</summary>
    public const int MaxLength = 128;

    private const string ResourceName = "Enterprise.CreatorService.common-passwords.txt";
    private readonly HashSet<string> _common;

    /// <summary>Loads the embedded deny list.</summary>
    public PasswordPolicy()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource {ResourceName} is missing.");
        using var reader = new StreamReader(stream);
        _common = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } line)
        {
            var entry = line.Trim();
            if (entry.Length > 0 && !entry.StartsWith('#'))
                _common.Add(entry);
        }
    }

    /// <summary>Number of deny-list entries (diagnostics/tests).</summary>
    public int CommonPasswordCount => _common.Count;

    /// <summary>Returns human-readable violations; empty when the password is acceptable.</summary>
    public IReadOnlyList<string> Validate(string? password, string? email = null)
    {
        if (string.IsNullOrEmpty(password))
            return ["Password is required."];

        var errors = new List<string>();
        if (password.Length < MinLength)
            errors.Add($"Password must be at least {MinLength} characters.");
        if (password.Length > MaxLength)
            errors.Add($"Password must be at most {MaxLength} characters.");
        if (errors.Count > 0)
            return errors;

        if (_common.Contains(password))
            errors.Add("Password is too common.");
        else if (password.All(c => c == password[0]))
            errors.Add("Password must not be a single repeated character.");

        if (!string.IsNullOrEmpty(email))
        {
            var localPart = email.Split('@')[0];
            if (string.Equals(password, email, StringComparison.OrdinalIgnoreCase)
                || string.Equals(password, localPart, StringComparison.OrdinalIgnoreCase))
                errors.Add("Password must not be your e-mail address.");
        }
        return errors;
    }
}
