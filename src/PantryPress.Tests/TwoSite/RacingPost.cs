using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace PantryPress.Tests.TwoSite;

/// <summary>
/// A second post taking a web address in the moment another save is checking it is free (PP5.6): the race the unique slug
/// index decides, and which a save's own row lock cannot prevent because the other post is another row.
/// <see cref="Configure"/> gives a harness's context the interceptor; the first save it sees inserts a post at
/// <paramref name="slug"/> through a connection of its own, outside that save's transaction.
/// </summary>
internal sealed class RacingPost(string connection, Guid site, string slug) : SaveChangesInterceptor
{
    /// <summary>How many saves were seen, so a test can prove the other post arrived exactly once.</summary>
    public int Saves { get; private set; }

    public void Configure(DbContextOptionsBuilder options) => options.AddInterceptors(this);

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (++Saves == 1)
        {
            await using var inserting = new SqlConnection(connection);
            await inserting.OpenAsync(cancellationToken);
            await using var command = inserting.CreateCommand();
            command.CommandText =
                """
                INSERT INTO [Posts] ([SiteId], [Id], [Title], [Slug], [Body], [Status], [CreatedAt], [UpdatedAt])
                VALUES (@site, NEWID(), N'The other post', @slug, N'{"version":1,"doc":{"type":"doc","content":[]}}', 0,
                        @at, @at)
                """;
            command.Parameters.AddWithValue("@site", site);
            command.Parameters.AddWithValue("@slug", slug);
            command.Parameters.AddWithValue("@at", new DateTimeOffset(2026, 11, 26, 9, 0, 0, TimeSpan.Zero));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        return result;
    }
}
