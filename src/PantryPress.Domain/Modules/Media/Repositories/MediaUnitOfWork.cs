using Microsoft.EntityFrameworkCore;
using PantryPress.Domain.Managers.Persistence;

namespace PantryPress.Domain.Modules.Media.Repositories;

/// <summary>
/// Commits what one Media facade call staged, inside the retry strategy and one transaction, so nothing above the
/// repositories sees EF Core (backend.md). The decisions are the facade's; this owns only how they are committed.
/// </summary>
internal sealed class MediaUnitOfWork(PantryPressDbContext db)
{
    /// <summary>
    /// Runs <paramref name="attempt"/> inside a transaction, again on each retry, and commits what it staged. Each attempt
    /// starts with nothing tracked, so a retry stages its own rows and never one a failed attempt left behind - and one whose
    /// commit landed before the connection failed finds its own row and stages nothing. Changes are accepted only once the
    /// transaction commits.
    /// </summary>
    public Task RunAsync(Func<CancellationToken, Task> attempt, CancellationToken cancellationToken) =>
        RunAsync(
            async token =>
            {
                await attempt(token);
                return true;
            },
            cancellationToken);

    /// <summary>As <see cref="RunAsync(Func{CancellationToken, Task}, CancellationToken)"/>, answering what the committed attempt answered.</summary>
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> attempt, CancellationToken cancellationToken)
    {
        var saved = false;
        T answer;
        try
        {
            answer = await db.Database.CreateExecutionStrategy().ExecuteAsync(
                async token =>
                {
                    db.ChangeTracker.Clear();
                    saved = false;
                    await using var transaction = await db.Database.BeginTransactionAsync(token);
                    var attempted = await attempt(token);
                    if (db.ChangeTracker.HasChanges())
                    {
                        await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, token);
                        saved = true;
                    }

                    await transaction.CommitAsync(token);
                    return attempted;
                },
                cancellationToken);
        }
        catch
        {
            // Nothing staged may go out with a later save, whatever ended this one.
            db.ChangeTracker.Clear();
            throw;
        }

        if (saved)
        {
            db.ChangeTracker.AcceptAllChanges();
        }
        else
        {
            db.ChangeTracker.Clear();
        }

        return answer;
    }
}
