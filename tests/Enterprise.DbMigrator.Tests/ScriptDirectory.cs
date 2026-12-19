namespace Enterprise.DbMigrator.Tests;

/// <summary>A temporary migrations directory, deleted on dispose.</summary>
internal sealed class ScriptDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("sma-migrator-").FullName;

    public ScriptDirectory Add(string name, string sql = "SELECT 1;")
    {
        File.WriteAllText(System.IO.Path.Combine(Path, name), sql);
        return this;
    }

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
