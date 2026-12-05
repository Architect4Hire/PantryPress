using System.Text.RegularExpressions;

namespace PantryPress.Tests.Hosting;

// Every test class that starts an AppHost of its own is serialized against the others (OneAppHostAtATime). xUnit runs
// collections in parallel up to the core count, and a class with no collection is a collection of its own, so a new class
// that forgets the attribute would quietly bring up one more SQL Server container beside all the rest - on a twelve-core
// machine that is more than Docker's whole budget, and the first casualty is the developer's own aspire run database.
public sealed partial class AppHostParallelismTests
{
    private static readonly DirectoryInfo Tests = new(Path.GetFullPath(Path.Combine(ThisDirectory(), "..")));

    // The two classes that define a collection of their own and share one AppHost through a fixture: those are serialized
    // among their own collection's classes already, and each brings up exactly one AppHost however many classes use it.
    private static readonly string[] SharedFixtures = ["MigratedDatabase.cs", "AccountApiFixture.cs"];

    [Fact]
    public void Every_class_that_starts_its_own_app_host_runs_one_at_a_time()
    {
        var starters = Tests.EnumerateFiles("*.cs", SearchOption.AllDirectories)
            // The call itself, so a file that only writes about the rule - this one, and the collection's own - is not a starter.
            .Where(f => File.ReadAllText(f.FullName).Contains("EphemeralAppHost.CreateAsync(", StringComparison.Ordinal))
            .Where(f => !SharedFixtures.Contains(f.Name))
            .ToList();

        Assert.NotEmpty(starters);
        foreach (var file in starters)
        {
            var text = File.ReadAllText(file.FullName);
            Assert.True(
                CollectionAttribute().IsMatch(text),
                $"{file.Name} starts an AppHost of its own, so it must carry [Collection(OneAppHostAtATime.Name)] "
                + "or share one through a fixture; without it xUnit may start its SQL Server beside every other class's.");
        }
    }

    // ...and the shared-fixture collections really are shared, so the count of AppHosts a run can have at once stays small.
    [Fact]
    public void The_shared_fixtures_each_define_one_collection()
    {
        foreach (var name in SharedFixtures)
        {
            var file = Assert.Single(Tests.EnumerateFiles(name, SearchOption.AllDirectories));
            Assert.Contains("[CollectionDefinition(", File.ReadAllText(file.FullName), StringComparison.Ordinal);
        }
    }

    // The test SQL Server is held to a buffer pool a test's database needs, not what the machine would allow.
    [Fact]
    public void The_test_sql_server_is_held_to_a_modest_buffer_pool()
    {
        Assert.Equal("512", EphemeralAppHost.SqlMemoryLimitMegabytes);
        Assert.Contains(
            "MSSQL_MEMORY_LIMIT_MB",
            File.ReadAllText(Path.Combine(ThisDirectory(), "EphemeralAppHost.cs")),
            StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\[Collection\(OneAppHostAtATime\.Name\)\]")]
    private static partial Regex CollectionAttribute();

    private static string ThisDirectory([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "") =>
        Path.GetDirectoryName(thisFile)!;
}
