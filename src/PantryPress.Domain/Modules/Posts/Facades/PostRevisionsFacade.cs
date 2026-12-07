using FluentValidation;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.DataLayer;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <inheritdoc cref="IPostRevisionsFacade"/>
/// <remarks>
/// History, comparison, and restore ask Sites for the caller's role on the site the route's policy entered, through the
/// same <see cref="PostCaller"/> a post's own routes use, so who reaches a post's history is exactly who reaches the post
/// (SITE-010, PP5.12).
/// </remarks>
internal sealed class PostRevisionsFacade(
    IValidator<SaveDraftRevisionRequest> saveValidator,
    IValidator<ListPostRevisionsRequest> listValidator,
    IValidator<ComparePostRevisionsRequest> compareValidator,
    IValidator<RestorePostRevisionRequest> restoreValidator,
    PostRevisionsDataLayer data,
    PostCaller caller,
    PostRecipeCards cards,
    PostPhotos photos,
    PostPhotoUsesDataLayer photoUses,
    PostDetailReader details,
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
                    return new PostRevisionSaved(id.Value, landed.Number, landed.CreatedAt, PostRevisionSaveOutcome.Created);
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
                        return new PostRevisionSaved(
                            latest.Id.Value,
                            latest.Number,
                            latest.CreatedAt,
                            PostRevisionSaveOutcome.Unchanged);
                    }

                    if (PostRevisionRules.BelongsWith(latest.CreatedAt, now))
                    {
                        return new PostRevisionSaved(
                            latest.Id.Value,
                            latest.Number,
                            latest.CreatedAt,
                            PostRevisionSaveOutcome.Coalesced);
                    }
                }

                var number = PostRevisionRules.NextNumber(await data.FindLatestNumberAsync(post, token));
                data.StageRevision(PostRevisionRules.NewRevision(id, post, number, PostRevisionKind.Draft, document, now));
                return new PostRevisionSaved(id.Value, number, now, PostRevisionSaveOutcome.Created);
            },
            cancellationToken);
    }

    public async Task<Result<PostRevisionPage>> ListAsync(
        AccountId account,
        string siteSlug,
        ListPostRevisionsRequest request,
        CancellationToken cancellationToken)
    {
        if (await listValidator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var role = await caller.RoleAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        var post = request.PostId;
        if (await data.FindBylineAsync(post, cancellationToken) is not { } byline
            || !PostEditor.Reaches(role.Value, account, byline.Author))
        {
            // One answer for a post that is not here and a post this Author may not see, so a refusal never says a post is
            // there (SITE-010, tenancy.md).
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
            [.. items.Select(r => new PostRevisionSummary(r.Id.Value, r.Number, r.Kind, r.CreatedAt))],
            more ? PostRevisionCursor.After(items[^1].Number) : null);
    }

    public async Task<Result<PostRevisionComparison>> CompareAsync(
        AccountId account,
        string siteSlug,
        ComparePostRevisionsRequest request,
        CancellationToken cancellationToken)
    {
        if (await compareValidator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var role = await caller.RoleAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        var post = request.PostId;
        if (await data.FindAsync(post, cancellationToken) is not { } row
            || !PostEditor.Reaches(role.Value, account, row.AuthorAccountId))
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
        AccountId account,
        string siteSlug,
        RestorePostRevisionRequest request,
        CancellationToken cancellationToken)
    {
        if (await restoreValidator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var role = await caller.RoleAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        // The validator read it, so it reads here.
        PostVersion.TryRead(request.Version, out var expected);

        // Two ids, minted once like the save's: the words as they stand, kept so a restore can be undone, and the restored
        // words themselves. A retry of a commit that landed meets its own rows.
        var kept = new PostRevisionId(Guid.NewGuid());
        var id = new PostRevisionId(Guid.NewGuid());
        var now = clock.UtcNow;
        var post = request.PostId;

        var outcome = await data.RunLockedAsync<Result<Restore>>(
            async token =>
            {
                if (await data.FindLockedAsync(post, token) is not { } row
                    || !PostEditor.Reaches(role.Value, account, row.AuthorAccountId))
                {
                    return PostErrors.PostNotFound;
                }

                if (await data.FindLandedAsync(id, post, token) is { } landed)
                {
                    // Its own earlier attempt landed. What it kept is named by the rule the attempt followed
                    // (PostRevisionRules.KeepsFirst): its own row if it wrote one, and otherwise the latest draft numbered
                    // below the restored one, which is the draft that already held the words it replaced.
                    var keptId = await data.FindLandedAsync(kept, post, token) is not null
                        ? kept
                        : (await data.FindLatestAsync(post, PostRevisionKind.Draft, token, below: landed.Number))?.Id
                            ?? throw new InvalidOperationException("A restore that landed kept no revision.");
                    return new Restore(row, Changed: true, id, landed.Number, landed.CreatedAt, keptId);
                }

                if (row.DeletedAt is not null)
                {
                    // A restore is a save, and nothing in the trash is edited (PP5.6).
                    return PostErrors.PostDeleted;
                }

                // The version asked for first, so a caller with a stale copy is not sent to reload only to be told then that
                // the version was never there.
                if (await data.FindContentAsync(request.Revision, post, token) is not { } content)
                {
                    return PostErrors.RevisionNotFound;
                }

                if (!PostRevisionRules.IsCurrent(expected, row.Version))
                {
                    return PostErrors.PostChanged;
                }

                var current = PostSnapshot.Of(row);
                var restored = PostRevisionRules.Restored(current, PostSnapshotJson.Read(content.SnapshotVersion, content.Snapshot));
                var (currentDocument, restoredDocument) = (PostSnapshotJson.Write(current), PostSnapshotJson.Write(restored));
                if (PostRevisionRules.IsRepeat(currentDocument.Hash, restoredDocument.Hash))
                {
                    // The post already says exactly this. Nothing is written, and the answer names the revision asked for.
                    return new Restore(row, Changed: false, content.Id, content.Number, content.CreatedAt, Kept: null);
                }

                // A restore is a save, not a read (PP5.4's hand-off): a recipe card the version shows must still be one of
                // the site's own, checked where the save is made, as every save of the post checks it (RCP-009). Recipes are
                // archived, never deleted, so this is a backstop; it answers as a save would, at the card's own place. And
                // every photo the version shows that the post does not name already must be one the blog may use (MED-001;
                // PP6.1a), so a version holding a photo refused since is not brought back. The featured and pinnable images
                // are not a version's words (PP6.1b): they stay as they stand, and count as photos the post already names.
                const string body = PostMessages.BodyField + ".";
                var unknown = (await cards.UnknownAsync(restored.Body, body, token))
                    .Concat(await photos.UnknownAsync(restored.Body, row.Images(), row, string.Empty, token))
                    .ToDictionary(StringComparer.Ordinal);
                if (unknown.Count > 0)
                {
                    return Error.Validation(unknown);
                }

                var number = PostRevisionRules.NextNumber(await data.FindLatestNumberAsync(post, token));
                var latest = await data.FindLatestAsync(post, PostRevisionKind.Draft, token);

                // A restore overwrites words that coalescing may have spared a row, so they are kept first: history alone
                // is then enough to undo a restore, unless they show a photo the blog may no longer use. Unless history
                // already holds them, in which case that revision is the one to go back to.
                PostRevisionId keeps;
                if (PostRevisionRules.KeepsFirst(latest, currentDocument.Hash))
                {
                    data.StageRevision(
                        PostRevisionRules.NewRevision(kept, post, number, PostRevisionKind.Draft, currentDocument, now));
                    keeps = kept;
                    number = PostRevisionRules.NextNumber(number);
                }
                else
                {
                    keeps = latest!.Id;
                }

                // Both rows are dated at the restore, so numbers and times stay in step: a save in the next few minutes
                // belongs with the restored revision (PostRevisionRules.BelongsWith).
                PostRevisionRules.Apply(restored, row, now);
                data.StageChangedPost(row);

                // The restored body names its own photos, and the images stand as they were (PP6.7's index, with the row).
                await photoUses.StageWorkingCopyAsync(post, row.Images(), restored.Body, token);
                data.StageRevision(
                    PostRevisionRules.NewRevision(id, post, number, PostRevisionKind.Draft, restoredDocument, now));
                return new Restore(row, Changed: true, id, number, now, keeps);
            },
            cancellationToken);

        if (!outcome.IsSuccess)
        {
            return outcome.Error;
        }

        // Built once the save has committed, so the version is the one the database gave the row: the version the editor's
        // next save sends (PP5.6's hand-off). The filing is read after the lock is gone; a restore never moves it.
        var done = outcome.Value;
        var revision = done.Changed
            ? new PostRevisionSaved(done.Revision.Value, done.Number, done.At, PostRevisionSaveOutcome.Created)
            : null;
        var detail = await details.ReadAsync(done.Post, revision, cancellationToken);
        return new PostRevisionRestored(detail, done.Changed, done.Revision.Value, done.Number, done.At, done.Kept?.Value);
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
            new PostRevisionSide(content.Id.Value, content.Number, content.CreatedAt),
            PostSnapshotJson.Read(content.SnapshotVersion, content.Snapshot));
    }

    private sealed record ComparisonSide(PostRevisionSide Side, PostSnapshot Snapshot);

    /// <summary>What a restore's attempt settled: the row it left, and what it did to history.</summary>
    private sealed record Restore(
        Post Post,
        bool Changed,
        PostRevisionId Revision,
        int Number,
        DateTimeOffset At,
        PostRevisionId? Kept);
}
