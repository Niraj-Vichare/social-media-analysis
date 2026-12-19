using Xunit;

namespace Enterprise.DbMigrator.Tests;

/// <summary>A misnamed or duplicated migration must fail the deployment, never be skipped or applied out of order.</summary>
public sealed class MigrationScriptLoaderTests
{
    [Fact]
    public void Scripts_are_returned_in_version_order_with_their_content()
    {
        using var dir = new ScriptDirectory().Add("V010__later.sql", "SELECT 10;").Add("V002__second.sql").Add("V001__first.sql", "SELECT 'é';").Add("README.md");

        var scripts = MigrationScriptLoader.Load(dir.Path);

        Assert.Equal(["V001__first.sql", "V002__second.sql", "V010__later.sql"], scripts.Select(s => s.Name));
        Assert.Equal("SELECT 'é';", scripts[0].Contents);
    }

    [Theory]
    [InlineData("1__x.sql")]
    [InlineData("V1__x.sql")]
    [InlineData("V001_x.sql")]
    [InlineData("V001__has-dash.sql")]
    [InlineData("V001__.sql")]
    public void Misnamed_script_is_rejected_by_name(string name)
    {
        using var dir = new ScriptDirectory().Add("V000__ok.sql").Add(name);
        Assert.Contains(name, Assert.Throws<MigrationScriptException>(() => MigrationScriptLoader.Load(dir.Path)).Message);
    }

    [Fact]
    public void Duplicate_version_is_rejected()
    {
        using var dir = new ScriptDirectory().Add("V001__a.sql").Add("V001__b.sql");
        Assert.Contains("V001 (V001__a.sql, V001__b.sql)", Assert.Throws<MigrationScriptException>(() => MigrationScriptLoader.Load(dir.Path)).Message);
    }

    [Fact]
    public void Empty_or_missing_directory_is_rejected()
    {
        using var dir = new ScriptDirectory();
        Assert.Throws<MigrationScriptException>(() => MigrationScriptLoader.Load(dir.Path));
        Assert.Throws<MigrationScriptException>(() => MigrationScriptLoader.Load(Path.Combine(dir.Path, "missing")));
    }

    [Fact]
    public void Repository_migrations_satisfy_the_contract() =>
        Assert.Equal("V001__initial_schema.sql", MigrationScriptLoader.Load(Path.Combine(AppContext.BaseDirectory, "migrations"))[0].Name);
}
