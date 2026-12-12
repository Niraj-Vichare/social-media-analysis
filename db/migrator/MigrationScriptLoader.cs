using System.Text;
using System.Text.RegularExpressions;
using DbUp.Engine;

namespace Enterprise.DbMigrator;

/// <summary>
/// Loads and validates migration files. Contract: every <c>*.sql</c> file in the directory must be
/// named <c>V###__description.sql</c> (TARGET_SPEC §5, §12), version numbers must be unique, and the
/// result is sorted ordinally by file name, which is the order DbUp applies them in.
/// Throws <see cref="MigrationScriptException"/> on any violation, so a misnamed file fails the
/// deployment instead of being silently skipped or applied out of order.
/// </summary>
public static partial class MigrationScriptLoader
{
    [GeneratedRegex(@"^V(?<version>\d{3})__[A-Za-z0-9_]+\.sql$", RegexOptions.CultureInvariant)]
    private static partial Regex FileNamePattern();

    /// <summary>Reads all migration scripts from <paramref name="directory"/>.</summary>
    public static IReadOnlyList<SqlScript> Load(string directory)
    {
        if (!Directory.Exists(directory))
        {
            throw new MigrationScriptException("directory does not exist");
        }

        var files = Directory.GetFiles(directory, "*.sql", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .OfType<string>()
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        if (files.Count == 0)
        {
            throw new MigrationScriptException("no *.sql files found");
        }

        var invalid = files.Where(name => !FileNamePattern().IsMatch(name)).ToList();
        if (invalid.Count > 0)
        {
            throw new MigrationScriptException($"file names must match V###__description.sql: {string.Join(", ", invalid)}");
        }

        var duplicateVersions = files
            .GroupBy(name => FileNamePattern().Match(name).Groups["version"].Value, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => $"V{group.Key} ({string.Join(", ", group)})")
            .ToList();
        if (duplicateVersions.Count > 0)
        {
            throw new MigrationScriptException($"duplicate version numbers: {string.Join("; ", duplicateVersions)}");
        }

        return files
            .Select(name => new SqlScript(name, File.ReadAllText(Path.Combine(directory, name), Encoding.UTF8)))
            .ToList();
    }
}

/// <summary>Raised when the migrations directory violates the naming/ordering contract.</summary>
public sealed class MigrationScriptException(string message) : Exception(message);
