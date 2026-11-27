using FluentValidation;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.DataLayer;
using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <inheritdoc cref="IPostsFacade"/>
/// <remarks>
/// Every call works on the site the route's policy entered, and asks Sites for the caller's role there - the membership the
/// policy already read, cached for the request (auth.md) - so an Author's reach is decided by the same lookup that let them
/// in. Each id a call mints - a new post's, a new revision's - is minted before its first attempt, so an attempt run again
/// after a commit that landed meets its own rows rather than adding others. Nothing here is audited or sent through the
/// outbox: editing a working copy changes nothing a reader sees (PP-D04), and the purge a published post owes is PP5.14's.
/// </remarks>
internal sealed class PostsFacade(
    IValidator<PostContent> contentValidator,
    IValidator<UpdatePostRequest> updateValidator,
    IValidator<ListPostsQuery> listValidator,
    PostsDataLayer data,
    IRecipesFacade recipes,
    ISiteMembershipFacade memberships,
    ISiteContext siteContext,
    IClock clock) : IPostsFacade
{
    public async Task<Result<PostDetail>> CreateAsync(
        AccountId account,
        string siteSlug,
        PostContent content,
        CancellationToken cancellationToken)
    {
        if (await contentValidator.CheckAsync(content, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var role = await RoleAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        var read = await ReadEditAsync(role.Value, account, current: null, content, string.Empty, cancellationToken);
        if (!read.IsSuccess)
        {
            return read.Error;
        }

        var edit = read.Value;
        var settled = await SettleSlugAsync(edit, post: null, current: null, cancellationToken);
        if (!settled.IsSuccess)
        {
            return settled.Error;
        }

        var slug = settled.Value;

        // Both ids are minted before the first attempt, so an attempt run again after a commit that landed meets its own
        // post and its own revision rather than making a second of either.
        var id = new PostId(Guid.NewGuid());
        var revisionId = new PostRevisionId(Guid.NewGuid());
        var now = clock.UtcNow;

        var saved = await data.RunLockedAsync<Result<PostSaved>>(
            async token =>
            {
                if (await data.FindLockedAsync(id, token) is { } landed)
                {
                    return new PostSaved(landed, await LandedRevisionAsync(revisionId, id, token));
                }

                var post = new Post { Id = id, CreatedAt = now, UpdatedAt = now, Status = PostStatus.Draft };
                PostEditor.Apply(post, edit, slug, now);
                data.StageNewPost(post);
                foreach (var row in PostEditor.Filing(id, edit))
                {
                    data.StageFiling(row);
                }

                // A new post's first draft revision, so its history starts with the words it was made with (POST-003).
                var revision = PostRevisionRules.NewRevision(
                    revisionId,
                    id,
                    PostRevisionRules.NextNumber(null),
                    PostRevisionKind.Draft,
                    PostSnapshotJson.Write(PostSnapshot.Of(post)),
                    now);
                data.StageRevision(revision);
                return new PostSaved(post, new PostRevisionSaved(revisionId, revision.Number, now, PostRevisionSaveOutcome.Created));
            },
            async token => await RefusedAsync(slug, post: null, edit, string.Empty, expected: null, token),
            cancellationToken);

        return await DetailAsync(saved, cancellationToken);
    }

    public async Task<Result<PostDetail>> GetAsync(
        AccountId account,
        string siteSlug,
        PostId post,
        CancellationToken cancellationToken)
    {
        var role = await RoleAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        if (await data.FindAsync(post, cancellationToken) is not { } row
            || !PostEditor.Reaches(role.Value, account, row.AuthorAccountId))
        {
            // One answer for a post that is not here and a post this Author may not see, so a refusal never says a post is
            // there (SITE-010, tenancy.md).
            return PostErrors.PostNotFound;
        }

        return await ReadDetailAsync(row, cancellationToken);
    }

    public async Task<Result<PostSummaryPage>> ListAsync(
        AccountId account,
        string siteSlug,
        ListPostsQuery query,
        CancellationToken cancellationToken)
    {
        if (await listValidator.CheckAsync(query, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var role = await RoleAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        var filter = PostListFilter.From(query);

        // An Author's list holds their own posts and nothing else, whatever they asked for; everyone else may narrow it to
        // their own. Decided here, from the role, so nothing a client sends widens it.
        var onlyAuthor = role.Value == SiteRole.Author || filter.Mine ? account : (AccountId?)null;

        // The validator read the cursor against this very filter, so anything that does not read here is a bug, never a
        // page one.
        PostListPosition? after = query.Cursor is null
            ? null
            : PostListCursor.TryRead(query.Cursor, filter, out var position)
                ? position
                : throw new InvalidOperationException("The list's cursor was not checked against its filter.");
        var limit = query.Limit ?? PostListCursor.DefaultLimit;

        // One more than asked for, so the answer knows whether there is another page without counting the site's posts.
        var rows = await data.ListPageAsync(filter, onlyAuthor, after, limit + 1, cancellationToken);
        var more = rows.Count > limit;
        var page = more ? rows.Take(limit).ToList() : rows;
        var next = more
            ? PostListCursor.After(new PostListPosition(page[^1].UpdatedAt, page[^1].Id), filter)
            : null;
        return new PostSummaryPage([.. page.Select(PostDetails.Summary)], next);
    }

    public async Task<Result<PostDetail>> UpdateAsync(
        AccountId account,
        string siteSlug,
        PostId post,
        UpdatePostRequest request,
        CancellationToken cancellationToken)
    {
        if (await updateValidator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var role = await RoleAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        PostVersion.TryRead(request.Version, out var expected);
        var content = request.Content!;
        var revisionId = new PostRevisionId(Guid.NewGuid());
        var now = clock.UtcNow;

        // What the refusal callback needs to explain itself: the address this save settled on, and the words it named.
        // Both are read inside the attempt, so they are held here for the callback that runs after it.
        string? slug = null;
        PostEdit? named = null;

        var saved = await data.RunLockedAsync<Result<PostSaved>>(
            async token =>
            {
                if (await data.FindLockedAsync(post, token) is not { } row
                    || !PostEditor.Reaches(role.Value, account, row.AuthorAccountId))
                {
                    return PostErrors.PostNotFound;
                }

                if (row.DeletedAt is not null)
                {
                    return PostErrors.PostDeleted;
                }

                var read = await ReadEditAsync(role.Value, account, row, content, "content.", token);
                if (!read.IsSuccess)
                {
                    return read.Error;
                }

                var edit = named = read.Value;
                var settled = await SettleSlugAsync(edit, row.Id, row.Slug, token);
                if (!settled.IsSuccess)
                {
                    return settled.Error;
                }

                slug = settled.Value;
                var filing = await data.FilingAsync(post, token);
                var wanted = PostEditor.Filing(post, edit);
                var before = PostSnapshotJson.Write(PostSnapshot.Of(row));
                var after = PostSnapshotJson.Write(PostSnapshot.Of(post, edit, slug));

                // Decided before anything is written, so a refusal leaves the row exactly as it was read - nothing a
                // refused attempt touched can be committed with it.
                //
                // The words first, like a recipe's save: a save that holds exactly what the post already holds - a retry
                // whose answer was lost, an autosave with nothing new, or the retry of an attempt whose commit landed -
                // saves nothing at all, whatever version it sent, so neither the version nor the history moves.
                if (PostRevisionRules.IsRepeat(before.Hash, after.Hash)
                    && edit.Author == row.AuthorAccountId
                    && Unmoved(filing, wanted))
                {
                    return new PostSaved(row, await LandedRevisionAsync(revisionId, post, token));
                }

                if (!PostRevisionRules.IsCurrent(expected, row.Version))
                {
                    return PostErrors.PostChanged;
                }

                // The post's row moves with every save that writes anything of it, so its one version guards its words,
                // its byline, and the words it is filed under alike - a save that only refiles it included.
                PostEditor.Apply(row, edit, slug, now);
                data.StageChangedPost(row);
                Refile(filing, wanted);

                // One revision per save, coalesced the way autosave's own call is (POST-003; PP5.4): the words are always
                // in the working copy, and history is spared a row for a save that belongs with the last one.
                var revision = await StageRevisionAsync(post, revisionId, after, now, token);
                return new PostSaved(row, revision);
            },
            async token => await RefusedAsync(slug, post, named, "content.", expected, token),
            cancellationToken);

        return await DetailAsync(saved, cancellationToken);
    }

    public Task<Result> DeleteAsync(AccountId account, string siteSlug, PostId post, CancellationToken cancellationToken) =>
        SetDeletedAsync(account, siteSlug, post, delete: true, cancellationToken);

    public Task<Result> RestoreAsync(AccountId account, string siteSlug, PostId post, CancellationToken cancellationToken) =>
        SetDeletedAsync(account, siteSlug, post, delete: false, cancellationToken);

    private async Task<Result> SetDeletedAsync(
        AccountId account,
        string siteSlug,
        PostId post,
        bool delete,
        CancellationToken cancellationToken)
    {
        var role = await RoleAsync(account, siteSlug, cancellationToken);
        if (!role.IsSuccess)
        {
            return role.Error;
        }

        var now = clock.UtcNow;
        string? slug = null;
        return await data.RunLockedAsync<Result>(
            async token =>
            {
                if (await data.FindLockedAsync(post, token) is not { } row
                    || !PostEditor.Reaches(role.Value, account, row.AuthorAccountId))
                {
                    return PostErrors.PostNotFound;
                }

                // Already where it was asked to be: nothing changes, so a retry hears the same answer. Neither deleting nor
                // putting back is an edit of the post, so its place in the list (UpdatedAt) stays where it was.
                if ((row.DeletedAt is not null) == delete)
                {
                    return Result.Success;
                }

                if (delete)
                {
                    if (row.Status is not PostStatus.Draft)
                    {
                        return PostErrors.PostNotDraft;
                    }

                    row.DeletedAt = now;
                    data.StageChangedPost(row);
                    return Result.Success;
                }

                // Its address was released when it was deleted, so it has to be free again before it comes back; the
                // database says the same thing if another post takes it in this moment.
                slug = row.Slug;
                if (await data.SlugHeldAsync(row.Slug, row.Id, token))
                {
                    return PostErrors.PostSlugTaken;
                }

                row.DeletedAt = null;
                data.StageChangedPost(row);
                return Result.Success;
            },
            async token => slug is not null && await data.SlugHeldAsync(slug, post, token)
                ? PostErrors.PostSlugTaken
                : throw new UnexplainedPostSave(),
            cancellationToken);
    }

    /// <summary>The post as a caller reads it; see <see cref="DetailAsync(Result{PostSaved}, CancellationToken)"/>.</summary>
    private Task<Result<PostDetail>> ReadDetailAsync(Post post, CancellationToken cancellationToken) =>
        DetailAsync(new PostSaved(post, null), cancellationToken);

    /// <summary>
    /// The post as a caller reads it, with the words it is filed under. Built once the save has committed, so the version
    /// is the one the database gave the row. The filing is read after the lock is gone, so it is the filing as it stands,
    /// which is this save's unless another request refiled the post in between - the same thing a read a moment later
    /// would say.
    /// </summary>
    private async Task<Result<PostDetail>> DetailAsync(Result<PostSaved> saved, CancellationToken cancellationToken)
    {
        if (!saved.IsSuccess)
        {
            return saved.Error;
        }

        var post = saved.Value.Post;
        return PostDetails.From(
            post,
            await data.FiledUnderAsync(post.Id, PostTermKind.Category, cancellationToken),
            await data.FiledUnderAsync(post.Id, PostTermKind.Tag, cancellationToken),
            saved.Value.Revision);
    }

    /// <summary>
    /// What an attempt answers about history when it saved nothing: the revision it would have written, if an earlier
    /// attempt's commit landed and wrote it, and otherwise nothing, because nothing was kept.
    /// </summary>
    private async Task<PostRevisionSaved?> LandedRevisionAsync(
        PostRevisionId revision,
        PostId post,
        CancellationToken cancellationToken) =>
        await data.FindLandedRevisionAsync(revision, post, cancellationToken) is { } landed
            ? new PostRevisionSaved(revision, landed.Number, landed.CreatedAt, PostRevisionSaveOutcome.Created)
            : null;

    /// <summary>
    /// Reads and checks everything a save means: the body against the block schema, who the post is by against the site's
    /// members, and the words it is filed under against the site's own categories and tags.
    /// </summary>
    private async Task<Result<PostEdit>> ReadEditAsync(
        SiteRole role,
        AccountId caller,
        Post? current,
        PostContent content,
        string prefix,
        CancellationToken cancellationToken)
    {
        var failures = new Dictionary<string, string[]>(StringComparer.Ordinal);

        // Read once here and kept: only the canonical form of what the reader returns is ever stored, never a caller's
        // bytes (PP5.2). The validator read it too, for its messages, and threw the document away.
        var body = content.Body is null
            ? null
            : BlockDocumentReader.Read(
                content.Body,
                prefix + PostMessages.BodyField + ".",
                (path, message) => failures[path] = [message]);

        var wanted = content.AuthorId is { } id ? new AccountId(id) : (AccountId?)null;
        if (!PostEditor.TrySettleAuthor(role, caller, current?.AuthorAccountId, wanted, current is null, out var author))
        {
            failures[prefix + PostMessages.AuthorField] = [PostMessages.AuthorNotYours];
        }
        else if (author is { } named && named != current?.AuthorAccountId
            && !await memberships.IsActiveMemberAsync(named, cancellationToken))
        {
            // Only a byline that moves is asked about, so a member removed from the blog never blocks saving a post they
            // wrote; who it is by is then changed on purpose, or it keeps their name until it is.
            failures[prefix + PostMessages.AuthorField] = [PostMessages.UnknownAuthor];
        }

        var edit = new PostEdit(
            content.Title ?? string.Empty,
            content.Slug,
            content.Excerpt,
            body!,
            author,
            content.SeoTitle,
            content.MetaDescription,
            content.CanonicalUrl,
            Ids(content.CategoryIds),
            Ids(content.TagIds));
        foreach (var (path, message) in await UnknownTermsAsync(edit, prefix, cancellationToken))
        {
            failures[path] = message;
        }

        // A recipe card names a recipe by id, and the reader checks only that it is an id (PP5.2): that the recipe is this
        // site's own is checked here, where the save is made, so one site's post can never point at another's recipe
        // (RCP-009, content.md). The photos an image or a gallery names wait for the media library (PP6.1), which is the
        // first prompt with a row to check them against.
        if (body is not null)
        {
            foreach (var (path, message) in await UnknownRecipesAsync(
                body,
                prefix + PostMessages.BodyField + ".",
                cancellationToken))
            {
                failures[path] = message;
            }
        }

        if (body is null && failures.Count == 0)
        {
            // The validator refuses a post with no content, so this is only ever reached by an in-process caller.
            failures[prefix + PostMessages.BodyField] = [BlockDocumentReader.NoContent];
        }

        return failures.Count > 0 ? Error.Validation(failures) : edit;

        static List<PostTermId> Ids(IReadOnlyList<Guid?>? ids) =>
            ids is null ? [] : [.. ids.Where(id => id is not null).Select(id => new PostTermId(id!.Value))];
    }

    /// <summary>
    /// The address the save uses: the one the caller sent, refused outright when another post holds it; otherwise the one
    /// the post already has, or - for a post that has none yet - one derived from its title, counted up from until a free
    /// address is found, because a derived address is one nobody chose.
    /// </summary>
    private async Task<Result<string>> SettleSlugAsync(
        PostEdit edit,
        PostId? post,
        string? current,
        CancellationToken cancellationToken)
    {
        if (edit.Slug is { } chosen)
        {
            // The shape and the site's own words were refused by the validator; only another post can refuse it here.
            return await data.SlugHeldAsync(chosen, post, cancellationToken)
                ? PostErrors.PostSlugTaken
                : chosen;
        }

        if (current is not null)
        {
            // A post that has an address keeps it unless another is sent: an address is what its readers and search engines
            // hold, and PP5.15 owns the redirect a published post's change leaves behind.
            return current;
        }

        if (!PostSlugs.TryDerive(edit.Title, out var derived))
        {
            return Error.Validation(new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                [PostMessages.SlugField] = [PostMessages.SlugUnreadable],
            });
        }

        var candidates = PostSlugs.Candidates(derived).ToList();
        var held = (await data.HeldSlugsAsync(candidates, cancellationToken)).ToHashSet(StringComparer.Ordinal);
        return candidates.FirstOrDefault(candidate => !held.Contains(candidate)) is { } free
            ? free
            : Error.Validation(new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                [PostMessages.SlugField] = [PostMessages.SlugExhausted],
            });
    }

    /// <summary>
    /// The field errors for every category or tag <paramref name="edit"/> names that is not one of the site's words of
    /// that kind, at its own place in the list the caller sent. Empty when every word named is the site's own, and no
    /// question is asked at all when the save names none.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string[]>> UnknownTermsAsync(
        PostEdit edit,
        string prefix,
        CancellationToken cancellationToken) =>
        edit.Categories.Count == 0 && edit.Tags.Count == 0
            ? new Dictionary<string, string[]>(StringComparer.Ordinal)
            : PostEditor.UnknownTerms(
                edit,
                await data.HeldTermIdsAsync(PostTermKind.Category, edit.Categories, cancellationToken),
                await data.HeldTermIdsAsync(PostTermKind.Tag, edit.Tags, cancellationToken),
                prefix);

    /// <summary>
    /// The field errors for every recipe card in <paramref name="body"/> that names a recipe this site does not have,
    /// asked of Recipes through its contract rather than read from its tables (ARCH-001). No question is asked at all when
    /// the post holds no card.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string[]>> UnknownRecipesAsync(
        BlockDocument body,
        string prefix,
        CancellationToken cancellationToken)
    {
        if (BlockReferences.Recipes(body) is not { Count: > 0 } cards)
        {
            return new Dictionary<string, string[]>(StringComparer.Ordinal);
        }

        var owned = await recipes.FindOwnedAsync([.. cards.Select(id => new RecipeId(id))], cancellationToken);
        return BlockReferences.UnknownRecipes(body, owned.Select(id => id.Value).ToHashSet(), prefix);
    }

    /// <summary>
    /// What a save answers when the database refused it, asked of the database rather than read off the failure: the
    /// address, when another post holds it now; otherwise a word the save named that the blog no longer has, at its own
    /// place in the list, because a category or tag taken off the blog as this save was filing the post under it is a
    /// thing to name rather than a post that changed.
    /// <para>
    /// <paramref name="changed"/> is what is left when neither explains it: for a save of a post that is there, the post
    /// itself moved - its filing rows did, which is the one thing its own lock does not hold - and reloading is what to do
    /// about that. For a create there is no such thing, so an unexplained refusal is a bug and throws rather than telling
    /// a blogger a post they were making had changed.
    /// </para>
    /// </summary>
    private async Task<Result<PostSaved>> RefusedAsync(
        string? slug,
        PostId? post,
        PostEdit? edit,
        string prefix,
        byte[]? expected,
        CancellationToken cancellationToken)
    {
        if (slug is not null && await data.SlugHeldAsync(slug, post, cancellationToken))
        {
            // An address the blogger chose: say so. One derived from the title is nobody's choice, so being told to pick a
            // different one would be nonsense - they typed a title - and they are asked for an address of their own
            // instead, which is the same thing a hundred posts of one title hear.
            return edit?.Slug is not null
                ? PostErrors.PostSlugTaken
                : Error.Validation(new Dictionary<string, string[]>(StringComparer.Ordinal)
                {
                    [prefix + PostMessages.SlugField] = [PostMessages.SlugExhausted],
                });
        }

        if (edit is not null && await UnknownTermsAsync(edit, prefix, cancellationToken) is { Count: > 0 } gone)
        {
            return Error.Validation(gone);
        }

        // The post itself moved under the save, which only a save of an existing post can mean, and only when the version
        // it read is no longer the row's.
        if (expected is not null
            && post is { } id
            && await data.FindAsync(id, cancellationToken) is { } row
            && !PostRevisionRules.IsCurrent(expected, row.Version))
        {
            return PostErrors.PostChanged;
        }

        throw new UnexplainedPostSave();
    }

    /// <summary>
    /// Stages the draft revision this save owes, under the same rules autosave's own call follows (PP5.4): nothing when the
    /// latest draft revision already holds these words or was made within the coalescing window, so a morning's typing
    /// leaves a history a person can read.
    /// </summary>
    private async Task<PostRevisionSaved?> StageRevisionAsync(
        PostId post,
        PostRevisionId id,
        PostSnapshotDocument document,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (await data.FindLatestRevisionAsync(post, PostRevisionKind.Draft, cancellationToken) is { } latest)
        {
            if (PostRevisionRules.IsRepeat(latest.ContentHash, document.Hash))
            {
                return new PostRevisionSaved(latest.Id, latest.Number, latest.CreatedAt, PostRevisionSaveOutcome.Unchanged);
            }

            if (PostRevisionRules.BelongsWith(latest.CreatedAt, now))
            {
                return new PostRevisionSaved(latest.Id, latest.Number, latest.CreatedAt, PostRevisionSaveOutcome.Coalesced);
            }
        }

        var number = PostRevisionRules.NextNumber(await data.FindLatestRevisionNumberAsync(post, cancellationToken));
        data.StageRevision(PostRevisionRules.NewRevision(id, post, number, PostRevisionKind.Draft, document, now));
        return new PostRevisionSaved(id, number, now, PostRevisionSaveOutcome.Created);
    }

    /// <summary>Whether the post is filed under exactly the words, in exactly the order, that <paramref name="wanted"/> says.</summary>
    private static bool Unmoved(IReadOnlyList<PostTermLink> filing, IReadOnlyList<PostTermLink> wanted)
    {
        if (filing.Count != wanted.Count)
        {
            return false;
        }

        var held = filing.ToDictionary(l => l.PostTermId, l => l.Position);
        return wanted.All(row => held.TryGetValue(row.PostTermId, out var position) && position == row.Position);
    }

    /// <summary>
    /// Stages the filing this save asks for: the rows for words the post is no longer under come off, the rows for words
    /// it has just been put under go on, and a word that moved in the order keeps its row and takes its new place.
    /// </summary>
    private void Refile(IReadOnlyList<PostTermLink> filing, IReadOnlyList<PostTermLink> wanted)
    {
        var asked = wanted.ToDictionary(row => row.PostTermId, row => row.Position);
        foreach (var row in filing)
        {
            if (asked.TryGetValue(row.PostTermId, out var position))
            {
                row.Position = position;
            }
            else
            {
                data.StageUnfiling(row);
            }
        }

        var held = filing.Select(row => row.PostTermId).ToHashSet();
        foreach (var row in wanted.Where(row => !held.Contains(row.PostTermId)))
        {
            data.StageFiling(row);
        }
    }

    /// <summary>The post a save left behind, and what that save did to its history.</summary>
    private sealed record PostSaved(Post Post, PostRevisionSaved? Revision);

    // The caller's role on the site the route's policy entered. The policy found it moments ago in this request, and the
    // membership lookup is cached for the request, so this asks the database nothing new.
    private async Task<Result<SiteRole>> RoleAsync(AccountId account, string siteSlug, CancellationToken cancellationToken)
    {
        if (await memberships.FindAsync(account, siteSlug, cancellationToken) is not { } membership)
        {
            return SiteErrors.SiteNotFound;
        }

        if (membership.SiteId != siteContext.Required)
        {
            throw new InvalidOperationException("The request's site is not the one its route names.");
        }

        return membership.Role;
    }
}
