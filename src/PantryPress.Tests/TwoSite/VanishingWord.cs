using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace PantryPress.Tests.TwoSite;

/// <summary>
/// A category or tag taken off the blog in the moment a post's save is filing the post under it (PP5.6): the race the
/// filing rows' <c>Cascade</c> keys make real, which a save cannot hold its own lock against because the word is not its
/// row. <see cref="Configure"/> gives a harness's context the interceptor; the first save it sees removes the word through
/// a connection of its own, outside that save's transaction, so the insert of the filing row meets a key that is gone.
/// </summary>
internal sealed class VanishingWord(string connection, Guid site, Guid term) : SaveChangesInterceptor
{
    /// <summary>How many saves were seen, so a test can prove the word vanished exactly once.</summary>
    public int Saves { get; private set; }

    public void Configure(DbContextOptionsBuilder options) => options.AddInterceptors(this);

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (++Saves == 1)
        {
            // Its own connection and its own transaction: the save being intercepted holds no lock on this row, which is
            // exactly why the race exists. The links the word carried go with it (Cascade).
            await using var removing = new SqlConnection(connection);
            await removing.OpenAsync(cancellationToken);
            await using var command = removing.CreateCommand();
            command.CommandText = "DELETE FROM [PostTerms] WHERE [SiteId] = @site AND [Id] = @term";
            command.Parameters.AddWithValue("@site", site);
            command.Parameters.AddWithValue("@term", term);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        return result;
    }
}
