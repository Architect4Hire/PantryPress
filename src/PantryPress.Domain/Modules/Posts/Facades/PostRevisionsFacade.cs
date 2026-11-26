using FluentValidation;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.DataLayer;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <inheritdoc cref="IPostRevisionsFacade"/>
internal sealed class PostRevisionsFacade(
    IValidator<SaveDraftRevisionRequest> saveValidator,
    IValidator<ListPostRevisionsRequest> listValidator,
    IValidator<ComparePostRevisionsRequest> compareValidator,
    IValidator<RestorePostRevisionRequest> restoreValidator,
    PostRevisionsDataLayer data,
    IClock clock) : IPostRevisionsFacade
{
    public async Task<Result<PostRevisionSaved>> SaveDraftRevisionAsync(
        SaveDraftRevisionRequest request,
        CancellationToken cancellationToken)
    {
        if (await saveValidator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        // Minted once, before any attempt, so a retry of a commit that landed meets its own revision rather than adding
        // another.
        var id = new PostRevisionId(Guid.NewGuid());
        var now = clock.UtcNow;
        var post = request.PostId;

        // Each attempt decides under the post's lock, which holds until the commit, so nothing it read can change before
        // what it staged is saved. A refusal, a repeat, or a coalesced save stages nothing, and saves nothing.
        return await data.RunLockedAsync<Result<PostRevisionSaved>>(
            async token =>
            {
                if (await data.FindLockedAsync(post, token) is not { } row)
                {
                    return PostErrors.PostNotFound;
                }

                if (await data.FindLandedAsync(id, post, token) is { } landed)
                {
                    return new PostRevisionSaved(id, landed.Number, landed.CreatedAt, PostRevisionSaveOutcome.Created);
                }

                if (!PostRevisionRules.IsCurrent(request.ExpectedVersion, row.Version))
                {
                    return PostErrors.PostChanged;
                }

                var document = PostSnapshotJson.Write(PostSnapshot.Of(row));
                if (await data.FindLatestAsync(post, PostRevisionKind.Draft, token) is { } latest)
                {
                    // The words first: a save that changes nothing is never a second row, however long ago the last one
                    // was. Then the clock: a save close behind the last one belongs with it (POST-003).
                    if (PostRevisionRules.IsRepeat(latest.ContentHash, document.Hash))
                    {
                        return new PostRevisionSaved(latest.Id, latest.Number, latest.CreatedAt, PostRevisionSaveOutcome.Unchanged);
                    }

                    if (PostRevisionRules.BelongsWith(latest.CreatedAt, now))
                    {
                        return new PostRevisionSaved(latest.Id, latest.Number, latest.CreatedAt, PostRevisionSaveOutcome.Coalesced);
                    }
                }

                var number = PostRevisionRules.NextNumber(await data.FindLatestNumberAsync(post, token));
                data.StageRevision(PostRevisionRules.NewRevision(id, post, number, PostRevisionKind.Draft, document, now));
                return new PostRevisionSaved(id, number, now, PostRevisionSaveOutcome.Created);
            },
            cancellationToken);
    }

    public async Task<Result<PostRevisionPage>> ListAsync(
        ListPostRevisionsRequest request,
        CancellationToken cancellationToken)
    {
        if (await listValidator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var post = request.PostId;
        if (await data.FindAsync(post, cancellationToken) is null)
        {
            return PostErrors.PostNotFound;
        }

        int? before = null;
        if (request.Cursor is not null)
        {
            // The validator reads it first, so anything here is a bug, not a caller's mistake.
            before = PostRevisionCursor.TryRead(request.Cursor, out var number)
                ? number
                : throw new InvalidOperationException("A cursor the validator accepted was not read.");
        }
        var limit = request.Limit ?? PostRevisionCursor.DefaultLimit;

        // One more than asked for, so the answer knows whether there is another page without counting the whole history.
        var page = await data.ListAsync(post, limit + 1, before, cancellationToken);
        var more = page.Count > limit;
        var items = more ? page.Take(limit).ToList() : page;
        return new PostRevisionPage(
            [.. items.Select(r => new PostRevisionSummary(r.Id, r.Number, r.Kind, r.CreatedAt))],
            more ? PostRevisionCursor.After(items[^1].Number) : null);
    }

    public async Task<Result<PostRevisionComparison>> CompareAsync(
        ComparePostRevisionsRequest request,
        CancellationToken cancellationToken)
    {
        if (await compareValidator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var post = request.PostId;
        if (await data.FindAsync(post, cancellationToken) is not { } row)
        {
            return PostErrors.PostNotFound;
        }

        // The working copy as it stands is one side a comparison may ask for; it is read once, when a side asks for it, and
        // used for either.
        PostSnapshot? working = null;
        var from = await SideAsync(request.From, post, row, () => working ??= PostSnapshot.Of(row), cancellationToken);
        if (from is null)
        {
            return PostErrors.RevisionNotFound;
        }

        var to = await SideAsync(request.To, post, row, () => working ??= PostSnapshot.Of(row), cancellationToken);
        if (to is null)
        {
            return PostErrors.RevisionNotFound;
        }

        var diff = PostRevisionDiff.Compare(from.Snapshot, to.Snapshot);
        return new PostRevisionComparison(from.Side, to.Side, diff.Fields, diff.Blocks);
    }

    public async Task<Result<PostRevisionRestored>> RestoreAsync(
        RestorePostRevisionRequest request,
        CancellationToken cancellationToken)
    {
        if (await restoreValidator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        // Two ids, minted once like the save's: the words as they stand, kept so a restore can be undone, and the restored
        // words themselves. A retry of a commit that landed meets its own rows.
        var kept = new PostRevisionId(Guid.NewGuid());
        var id = new PostRevisionId(Guid.NewGuid());
        var now = clock.UtcNow;
        var post = request.PostId;

        return await data.RunLockedAsync<Result<PostRevisionRestored>>(
            async token =>
            {
                if (await data.FindLockedAsync(post, token) is not { } row)
                {
                    return PostErrors.PostNotFound;
                }

                if (await data.FindLandedAsync(id, post, token) is { } landed)
                {
                    return new PostRevisionRestored(Changed: true, id, landed.Number, landed.CreatedAt);
                }

                if (!PostRevisionRules.IsCurrent(request.ExpectedVersion, row.Version))
                {
                    return PostErrors.PostChanged;
                }

                if (await data.FindContentAsync(request.Revision, post, token) is not { } content)
                {
                    return PostErrors.RevisionNotFound;
                }

                var current = PostSnapshot.Of(row);
                var restored = PostRevisionRules.Restored(current, PostSnapshotJson.Read(content.SnapshotVersion, content.Snapshot));
                var (currentDocument, restoredDocument) = (PostSnapshotJson.Write(current), PostSnapshotJson.Write(restored));
                if (PostRevisionRules.IsRepeat(currentDocument.Hash, restoredDocument.Hash))
                {
                    // The post already says exactly this. Nothing is written, and the answer names the revision asked for.
                    return new PostRevisionRestored(Changed: false, content.Id, content.Number, content.CreatedAt);
                }

                var number = PostRevisionRules.NextNumber(await data.FindLatestNumberAsync(post, token));
                var latest = await data.FindLatestAsync(post, PostRevisionKind.Draft, token);

                // A restore overwrites words that coalescing may have spared a row, so they are kept first: history alone
                // is then enough to undo a restore. Unless history already holds them, in which case there is nothing to
                // keep.
                if (latest is null || !PostRevisionRules.IsRepeat(latest.ContentHash, currentDocument.Hash))
                {
                    data.StageRevision(
                        PostRevisionRules.NewRevision(kept, post, number, PostRevisionKind.Draft, currentDocument, now));
                    number = PostRevisionRules.NextNumber(number);
                }

                // Both rows are dated at the restore, so numbers and times stay in step: a save in the next few minutes
                // belongs with the restored revision (PostRevisionRules.BelongsWith).
                PostRevisionRules.Apply(restored, row, now);
                data.StageRevision(
                    PostRevisionRules.NewRevision(id, post, number, PostRevisionKind.Draft, restoredDocument, now));
                return new PostRevisionRestored(Changed: true, id, number, now);
            },
            cancellationToken);
    }

    /// <summary>
    /// One side of a comparison: the revision <paramref name="revision"/> names, or the working copy when it names none.
    /// Null when that id is not one of this post's revisions.
    /// </summary>
    private async Task<ComparisonSide?> SideAsync(
        PostRevisionId? revision,
        PostId post,
        Post row,
        Func<PostSnapshot> working,
        CancellationToken cancellationToken)
    {
        if (revision is not { } id)
        {
            return new ComparisonSide(new PostRevisionSide(null, null, row.UpdatedAt), working());
        }

        if (await data.FindContentAsync(id, post, cancellationToken) is not { } content)
        {
            return null;
        }

        return new ComparisonSide(
            new PostRevisionSide(content.Id, content.Number, content.CreatedAt),
            PostSnapshotJson.Read(content.SnapshotVersion, content.Snapshot));
    }

    private sealed record ComparisonSide(PostRevisionSide Side, PostSnapshot Snapshot);
}
