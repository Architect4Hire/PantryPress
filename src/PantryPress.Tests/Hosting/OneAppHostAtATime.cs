namespace PantryPress.Tests.Hosting;

/// <summary>
/// The collection every test class that starts an AppHost of its own belongs to, so only one of them runs at a time.
/// <para>
/// xUnit runs test collections in parallel, up to the machine's core count, and a class with no collection of its own is a
/// collection of its own. Each AppHost brings up a SQL Server container of about a gibibyte, a Redis, a storage emulator and
/// five projects, so without this every such class could start one at once - on a twelve-core machine that is more SQL Server
/// than Docker's whole budget, and the first thing it takes down is the developer's own <c>aspire run</c> database. The
/// classes here are serialized against each other; the unit tests, and the two collections that share one AppHost through a
/// fixture (<see cref="Persistence.MigratedDatabase"/> and <c>AccountApiFixture</c>), still run alongside them.
/// </para>
/// <para>
/// A new test class that calls <see cref="EphemeralAppHost.CreateAsync"/> joins this collection;
/// <c>AppHostParallelismTests</c> fails if one does not.
/// </para>
/// </summary>
[CollectionDefinition(Name)]
public sealed class OneAppHostAtATime
{
    public const string Name = "one app host at a time";
}
