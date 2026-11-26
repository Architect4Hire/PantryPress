using Microsoft.EntityFrameworkCore;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Repositories;

/// <summary>
/// Commits what one facade call staged, inside the retry strategy and one transaction, so nothing above the repositories
/// sees EF Core (backend.md, "The transaction, as built"). The decisions are the facade's; this owns only how they are
/// committed. The same shape as Recipes' unit of work (PP4.4), held here because a module never reaches another's
/// repositories (backend.md: the unit of work is the module's). The two bodies are the same: a fix to one belongs in the
/// other, and a third module is the moment to put the body in <c>Managers/Persistence</c> and leave each module the seam.
/// </summary>
internal sealed class PostsUnitOfWork(PantryPressDbContext db)
{
    /// <summary>
    /// Runs <paramref name="attempt"/> inside a transaction, again on each retry, and commits what it staged. Each attempt
    /// starts with nothing tracked, so a retry stages its own rows and never one a failed attempt left behind; an attempt
    /// that takes a lock - <c>PostRepository.FindLockedAsync</c> - holds it to the commit, so what it decided under the lock
    /// still holds when it is saved. Changes are accepted only once the transaction commits. An attempt stages only what it
    /// means to save: one that answers a refusal, a repeat, or a coalesced save stages nothing, and nothing is saved.
    /// <para>
    /// A save that breaks a key or index - which a lock-guarded rule makes unreachable - is a bug, and throws.
    /// </para>
    /// </summary>
    public async Task<T> RunLockedAsync<T>(Func<CancellationToken, Task<T>> attempt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attempt);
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
                    var result = await attempt(token);
                    if (db.ChangeTracker.HasChanges())
                    {
                        await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, token);
                        saved = true;
                    }

                    await transaction.CommitAsync(token);
                    return result;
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

    /// <summary>
    /// Saves the new categories or tags staged for one call (PP5.5). One word is one row, so this needs no transaction of
    /// its own: the unique slug index is the last word on two words racing for one address, and asking the database again
    /// rather than reading its error numbers keeps its message from ever reaching a caller. A commit that landed before a
    /// transient fault meets its own rows on the retry, which is a save, never a refusal of the caller's own new word, and
    /// each word is given back the version its row holds, so the answer is one a later save can be read by.
    /// </summary>
    /// <param name="kind">The kind the words are of, which their addresses are unique within.</param>
    /// <param name="staged">The words staged, which a save fills the versions of.</param>
    public async Task<PostTermSaveOutcome> SaveNewTermsAsync(
        PostTermKind kind,
        IReadOnlyCollection<PostTerm> staged,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(staged);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return PostTermSaveOutcome.Saved;
        }
        catch (Exception failure) when (failure is not DbUpdateException)
        {
            // Nothing staged may go out with a later save, whatever ended this one - a cancellation included, as
            // RunLockedAsync does for a post's revisions.
            db.ChangeTracker.Clear();
            throw;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var ids = staged.Select(t => t.Id).ToList();
            var landed = await db.Set<PostTerm>()
                .AsNoTracking()
                .Where(t => t.Kind == kind && ids.Contains(t.Id))
                .Select(t => new { t.Id, t.Version })
                .ToListAsync(cancellationToken);
            if (landed.Count == staged.Count)
            {
                // The retry of a commit that landed met its own rows. Clearing the tracker left the staged words without
                // the versions the database wrote, and an answer carrying none is one no later save could be read by, so
                // each is given the version its row holds.
                var versions = landed.ToDictionary(row => row.Id, row => row.Version);
                foreach (var term in staged)
                {
                    term.Version = versions[term.Id];
                }

                return PostTermSaveOutcome.Saved;
            }

            var slugs = staged.Select(t => t.Slug).ToList();
            if (await db.Set<PostTerm>().AnyAsync(t => t.Kind == kind && slugs.Contains(t.Slug), cancellationToken))
            {
                return PostTermSaveOutcome.SlugTaken;
            }

            throw;
        }
    }

    /// <summary>
    /// Saves a change to one category or tag, or its removal (PP5.5). Its row version is the last word on two edits at
    /// once, and the unique slug index on a new address another word took at the same moment; as for a new word, the
    /// database is asked again rather than read for error numbers. A removal takes the word off the posts that carried it
    /// in the same statement's transaction (<c>Cascade</c>), so a post is never left filed under a word that is gone.
    /// <para>
    /// A statement that moved no row is asked about rather than guessed at, as a member change is on the same fault
    /// (PP2.11b): if the word now stands exactly as this save asked - a change whose commit landed before a transient
    /// fault, or the same change made by someone else - that is <see cref="PostTermSaveOutcome.Saved"/>, with the version
    /// the row holds, so a retried commit is never reported as a conflict and a removal still answers how many posts it
    /// came off. Anything else is <see cref="PostTermSaveOutcome.Changed"/>, or
    /// <see cref="PostTermSaveOutcome.Gone"/> for a change to a word that is no longer there. Nothing is ever saved twice.
    /// </para>
    /// </summary>
    /// <param name="kind">The kind the word is of.</param>
    /// <param name="term">The word as this save asked it to stand; for a removal, as it was read.</param>
    /// <param name="removal">Whether the word was being removed rather than changed.</param>
    public async Task<PostTermSaveOutcome> SaveTermChangeAsync(
        PostTermKind kind,
        PostTerm term,
        bool removal,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(term);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return PostTermSaveOutcome.Saved;
        }
        catch (Exception failure) when (failure is not DbUpdateException)
        {
            // As above: nothing staged may go out with a later save, whatever ended this one.
            db.ChangeTracker.Clear();
            throw;
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            var row = await db.Set<PostTerm>()
                .AsNoTracking()
                .SingleOrDefaultAsync(t => t.Id == term.Id && t.Kind == kind, cancellationToken);
            if (removal)
            {
                // The word is gone, by this save's own landed commit or by another request's removal: either way it stands
                // as this one asked, and the count it answers with was taken before either.
                return row is null ? PostTermSaveOutcome.Saved : PostTermSaveOutcome.Changed;
            }

            if (row is null)
            {
                return PostTermSaveOutcome.Gone;
            }

            if (!Stands(row, term))
            {
                return PostTermSaveOutcome.Changed;
            }

            term.Version = row.Version;
            return PostTermSaveOutcome.Saved;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (await db.Set<PostTerm>().AnyAsync(t => t.Kind == kind && t.Slug == term.Slug && t.Id != term.Id, cancellationToken))
            {
                return PostTermSaveOutcome.SlugTaken;
            }

            throw;
        }
    }

    /// <summary>Whether <paramref name="row"/> holds exactly the words <paramref name="asked"/> was being saved with.</summary>
    private static bool Stands(PostTerm row, PostTerm asked) =>
        string.Equals(row.Name, asked.Name, StringComparison.Ordinal)
        && string.Equals(row.Slug, asked.Slug, StringComparison.Ordinal)
        && string.Equals(row.Description, asked.Description, StringComparison.Ordinal);
}
