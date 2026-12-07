using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.DataLayer;
using PantryPress.Domain.Modules.Recipes.Contracts;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <summary>
/// One publish of one post, on the site the caller's scope entered (POST-005, PP-D04; PP5.14): the steps a publish now
/// takes (<see cref="PostPublishingFacade"/>) and a schedule's time come (<see cref="PostScheduledPublishingFacade"/>, PP5.16)
/// alike, held once so the two never decide a publish differently. Facade-level, as <see cref="PostChecklist"/> is: it
/// owns the publish's transaction through the data layer, and holds no rule of its own.
/// <para>
/// A publish runs in three steps, because two modules' units of work never nest (PP5.13's review): first the cheap
/// refusals, with nothing locked - who reaches the post, the trash, the caller's address (ACCT-001), and the readiness
/// check (POST-006); then Recipes freezes the cards' recipes as published revisions, in its own unit of work; then, under
/// the post's lock, everything is decided again from the row as it now stands, the recipes exactly as they were frozen, and
/// the photos as Media answers for them then, and the published revision, the post's move, and the build's message commit
/// together or not at all.
/// </para>
/// <para>
/// A publish refused after the recipes were frozen leaves their published revisions behind, pinned by no post. They are
/// append-only and harmless - a recipe revision is a copy, and readers see only what a post pins - and the next publish of
/// unchanged recipes reuses them rather than adding more.
/// </para>
/// <para>
/// A publish that writes a new revision also compares it with the published revision before it (PP5.15): a post moved from
/// the address readers were last shown leaves a redirect behind there, one that takes back an address it once left loses
/// its redirect from it, and a material change to what readers read moves its "Updated on" date. All of it commits with the
/// revision, or none of it does.
/// </para>
/// <para>
/// Ids are minted before the first attempt, so an attempt run again after a commit that landed meets its own revision. The
/// outbox message is staged inside the attempt, so a retried attempt stages it again and only a commit sends it. Nothing is
/// audited: publishing is a blogger's content, not a security or operator action (backend.md; the publishing API audits its
/// own calls, PP18.7).
/// </para>
/// </summary>
internal sealed class PostPublisher(
    PostsDataLayer data,
    PostPhotoUsesDataLayer photoUses,
    PostChecklist checklist,
    PostPhotos photos,
    IRecipeRevisionsFacade recipeRevisions,
    IOutbox outbox,
    IClock clock)
{
    /// <summary>
    /// A due schedule's post no longer set for that time (PP5.16). Never a route's answer: only a schedule's publish can
    /// meet it, and its handler reads it as stale.
    /// </summary>
    public static readonly Error NotDue = new(
        ErrorKind.Conflict,
        "post-schedule-not-due",
        "This post is no longer set to publish at that time.");

    public async Task<Result<PostPublishOutcome>> PublishAsync(PostPublishCall call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        var post = call.Post;

        // The cheap refusals first, nothing locked, in the order the contract names them.
        if (await data.FindAsync(post, cancellationToken) is not { } read || !call.Reaches(read.AuthorAccountId))
        {
            return PostErrors.PostNotFound;
        }

        // A schedule's publish acts only while the post is still set for its time: cancelled, moved, or published already,
        // it does nothing. Asked before anything else is, and again under the lock.
        if (call.Due is { } due && !PostScheduling.IsSetFor(read, due))
        {
            return NotDue;
        }

        if (read.DeletedAt is not null)
        {
            return PostErrors.PostDeleted;
        }

        // The blog asks for this caller's posts to be reviewed (POST-010; PP5.17): nothing past here is theirs to do.
        if (call.NeedsReview)
        {
            return PostErrors.ReviewRequired;
        }

        // An approval publishes only a post waiting for one: asked here, and again under the lock.
        if (call.Approving && !PostReview.IsWaiting(read))
        {
            return PostErrors.PostNotSubmitted;
        }

        if (!await checklist.ConfirmedAsync(call.Account, cancellationToken))
        {
            return AccountErrors.EmailNotVerified;
        }

        var readBody = BlockDocumentJson.Read(read.Body);
        if (!PostReadinessCheck.IsReady(await checklist.ItemsAsync(read, readBody, confirmed: true, cancellationToken)))
        {
            return PostErrors.PostNotReady;
        }

        // A stale version is refused before a recipe is frozen, so the commonest conflict - an autosave the caller has not
        // seen - freezes nothing. Not for a post already published or on its way: a publish of exactly what it already
        // shows is a repeat whatever version it sent, and only the frozen recipes can say whether it is one. The lock below
        // asks again either way. A schedule's publish sends no version: it publishes the post as it stands then.
        if (call.Expected is { } expected
            && !PostPublishing.IsPublished(read.Status)
            && !PostRevisionRules.IsCurrent(expected, read.Version))
        {
            return PostErrors.PostChanged;
        }

        // Recipes freezes the cards' recipes in its own unit of work, before the post's lock is taken.
        var cards = BlockReferences.Recipes(readBody);
        var frozen = cards.Count == 0
            ? []
            : await recipeRevisions.PublishForPostAsync([.. cards.Select(id => new RecipeId(id))], cancellationToken);

        var revisionId = new PostRevisionId(Guid.NewGuid());
        var redirectId = new PostRedirectId(Guid.NewGuid());
        var now = clock.UtcNow;

        // Set by an attempt that staged the move, and kept across the retry of one whose commit landed: a post published
        // again unchanged writes no revision for that retry to find, so this is how it knows the move was its own.
        var staged = false;

        return await data.RunLockedAsync<Result<PostPublishOutcome>>(
            async token =>
            {
                if (await data.FindLockedAsync(post, token) is not { } row || !call.Reaches(row.AuthorAccountId))
                {
                    return PostErrors.PostNotFound;
                }

                if (await data.FindLandedRevisionAsync(revisionId, post, token) is { } landed)
                {
                    // Its own earlier attempt landed: the revision, the move, and the message are all already committed.
                    return new PostPublishOutcome(row, Changed: true, revisionId, landed.Number, landed.CreatedAt);
                }

                if (call.Due is { } dueAt && !PostScheduling.IsSetFor(row, dueAt))
                {
                    // Not set for its time any more - unless this very call moved it, in an attempt whose commit landed and
                    // wrote no revision of its own (a post taken down, set to come back unchanged): that one published it.
                    if (!staged || await data.FindLatestRevisionAsync(post, PostRevisionKind.Published, token) is not { } head)
                    {
                        return NotDue;
                    }

                    return new PostPublishOutcome(row, Changed: true, head.Id, head.Number, head.CreatedAt);
                }

                if (row.DeletedAt is not null)
                {
                    return PostErrors.PostDeleted;
                }

                if (call.Approving && !PostReview.IsWaiting(row))
                {
                    // Approved since - unless this very call did it, in an attempt whose commit landed and wrote no revision
                    // of its own (an update approved with nothing new to show): that one published it.
                    if (!staged || await data.FindLatestRevisionAsync(post, PostRevisionKind.Published, token) is not { } head)
                    {
                        return PostErrors.PostNotSubmitted;
                    }

                    return new PostPublishOutcome(row, Changed: true, head.Id, head.Number, head.CreatedAt);
                }

                var words = PostSnapshot.Of(row);
                var body = words.Body;
                var snapshot = PostPublishing.Snapshot(
                    words,
                    row.Images(),
                    await data.FiledUnderAsync(post, PostTermKind.Category, token),
                    await data.FiledUnderAsync(post, PostTermKind.Tag, token),
                    frozen);
                var document = snapshot is null ? null : PostSnapshotJson.WritePublished(snapshot);
                var latest = await data.FindLatestRevisionAsync(post, PostRevisionKind.Published, token);

                // What readers were last shown, read under the lock like everything a publish decides by (PP5.15), and only
                // when the hash alone does not say this publish is a repeat of it: where the post was, for the redirect its
                // move leaves behind; what it said, for its "Updated on" date; and whether it is a repeat after all - a
                // revision written in an earlier format (PP6.1b's format 3 added the images) hashes differently from the
                // same post written today, so it is compared in today's format.
                var previous = document is null || latest is null || PostRevisionRules.IsRepeat(latest.ContentHash, document.Hash)
                    ? null
                    : await PublishedAsync(latest.Id, post, token);
                var repeat = document is not null && latest is not null
                    && (previous is null || PostPublishing.IsRepeat(previous, document));

                // Already published with exactly this: nothing is done, whatever version was sent, so a publish whose answer
                // was lost is safe to send again. Unless this very call moved it, in an attempt whose commit landed.
                if (repeat && PostPublishing.IsPublished(row.Status))
                {
                    // A publish of an update that shows readers nothing new still answers a review the post was in - an
                    // approval, or an Editor's publish of a post waiting: it is taken out of review, and nothing else moves
                    // (PP5.17). With no review to answer, nothing is done at all.
                    if (row.ReviewState != PostReviewState.None)
                    {
                        PostReview.Clear(row);
                        data.StageChangedPost(row);
                        staged = true;
                        return new PostPublishOutcome(row, Changed: true, latest!.Id, latest.Number, latest.CreatedAt);
                    }

                    return new PostPublishOutcome(row, Changed: staged, latest!.Id, latest.Number, latest.CreatedAt);
                }

                if (call.Expected is { } current && !PostRevisionRules.IsCurrent(current, row.Version))
                {
                    return PostErrors.PostChanged;
                }

                // The version is the one read before the recipes were frozen, so a card not frozen names a recipe the blog
                // does not have: a backstop, since every save checks its cards (RCP-009), answered at the card's own place.
                if (snapshot is null || document is null)
                {
                    var owned = frozen.Select(f => f.Readiness.Id.Value).ToHashSet();
                    return Error.Validation(BlockReferences.UnknownRecipes(body, owned, PostMessages.BodyField + "."));
                }

                // Again, from the recipes exactly as they were frozen and the photos as they now stand: a recipe archived or
                // emptied, or a photo refused, since the first look is caught here, never published. The photos are not
                // locked: every one a publish shows is one the working copy names, which the uses index already holds, so no
                // photo can be deleted from under it (PP6.7); one refused after this is never shown, because only a ready
                // photo is (PP7.11).
                var usable = await photos.UsableAsync(row.Images(), body, token);
                var items = PostReadinessCheck.Check(
                    PostReadinessInput.Of(row, body, emailConfirmed: true, [.. frozen.Select(f => f.Readiness)], usable));
                if (!PostReadinessCheck.IsReady(items))
                {
                    return PostErrors.PostNotReady;
                }

                // A post taken down and published again with nothing changed shows the revision it was published with: its
                // address and its words are the ones readers were last shown, so it leaves no redirect and moves no date.
                PostPublishOutcome answer;
                var material = false;
                if (repeat)
                {
                    answer = new PostPublishOutcome(row, Changed: true, latest!.Id, latest.Number, latest.CreatedAt);
                }
                else
                {
                    material = PostPublishing.IsMaterial(previous, snapshot);
                    await StageRedirectsAsync(post, previous?.Words.Slug, words.Slug, redirectId, now, token);

                    var number = PostRevisionRules.NextNumber(await data.FindLatestRevisionNumberAsync(post, token));
                    data.StageRevision(PostRevisionRules.NewPublishedRevision(revisionId, post, number, document, now));
                    answer = new PostPublishOutcome(row, Changed: true, revisionId, number, now);
                }

                PostPublishing.Publish(row, now, material);
                data.StageChangedPost(row);

                // What readers are shown now names these photos, in the uses index a delete reads (PP6.7): the snapshot
                // made live, which a repeat's is the same as.
                await photoUses.StagePublishedAsync(post, snapshot, token);
                outbox.Enqueue(new PostPublishedMessage(post.Value, answer.Revision.Value), SiteScope.Current);
                staged = true;
                return answer;
            },
            cancellationToken);
    }

    /// <summary>
    /// The whole of a published revision of <paramref name="post"/>. It is one the post's own history just named, so a
    /// revision missing here is a bug, and throws.
    /// </summary>
    private async Task<PublishedPostSnapshot> PublishedAsync(PostRevisionId revision, PostId post, CancellationToken cancellationToken)
    {
        var content = await data.FindRevisionContentAsync(revision, post, cancellationToken)
            ?? throw new InvalidOperationException($"Post {post.Value:D}'s latest published revision {revision.Value:D} is not there.");
        return PostSnapshotJson.ReadPublished(content.SnapshotVersion, content.Snapshot);
    }

    /// <summary>
    /// Stages what a publish at <paramref name="slug"/> does to the post's own redirects (POST-007; PP5.15): one from the
    /// address readers were last shown, when the post is moving away from it, and none any longer from the address it now
    /// takes. Read and staged under the post's lock, which every publish of it holds, so only this post's publishes ever
    /// write its redirects.
    /// </summary>
    private async Task StageRedirectsAsync(
        PostId post,
        string? previousSlug,
        string slug,
        PostRedirectId redirectId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var own = await data.RedirectsToAsync(post, cancellationToken);
        var plan = PostRedirects.Plan(previousSlug, slug, [.. own.Select(r => r.FromSlug)]);
        if (plan.Remove is { } taken)
        {
            data.StageRedirectRemoved(own.Single(r => string.Equals(r.FromSlug, taken, StringComparison.Ordinal)));
        }

        if (plan.Add is { } left)
        {
            data.StageRedirect(PostRedirects.NewRedirect(redirectId, left, post, now));
        }
    }
}

/// <summary>
/// What a publish ended with: the post's row as it committed, and the published revision readers will see. Not yet an answer:
/// a facade with a caller to answer reads the post as they see it (<see cref="PostDetailReader"/>), and the Worker, which has
/// none, reads nothing more (PP5.19).
/// </summary>
internal sealed record PostPublishOutcome(Post Post, bool Changed, PostRevisionId Revision, int Number, DateTimeOffset At);

/// <summary>Who is publishing which post, and on what terms.</summary>
/// <param name="Post">The post, on the scope's site.</param>
/// <param name="Reaches">Whether the publisher reaches a post by this author (SITE-010), asked of the row before and under the lock.</param>
/// <param name="Account">The account whose confirmed address the publish needs (ACCT-001).</param>
/// <param name="Expected">The version the caller read; none for a schedule's publish, which takes the post as it stands.</param>
/// <param name="Due">The instant a schedule's publish was set for; none for a publish now.</param>
/// <param name="NeedsReview">
/// Whether the blog asks for this publisher's posts to be reviewed (POST-010; PP5.17): the publish is then refused once the
/// post is found and not deleted, before anything is frozen.
/// </param>
/// <param name="Approving">
/// Whether this publish is a reviewer's approval (PP5.17): it publishes only a post waiting for review, and takes it out of
/// review even when readers would be shown nothing new.
/// </param>
internal sealed record PostPublishCall(
    PostId Post,
    Func<AccountId?, bool> Reaches,
    AccountId Account,
    byte[]? Expected,
    DateTimeOffset? Due,
    bool NeedsReview = false,
    bool Approving = false);
