using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Recipes.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// Where publishing and taking down move a post, and what a published revision freezes (POST-005, PP-D04; PP5.14). Pure.
/// <para>
/// A post is never made live here: publishing one readers cannot see yet - a draft, one set for later, one taken down - makes
/// it <see cref="PostStatus.Publishing"/>, and only the page build's confirmation makes it
/// <see cref="PostStatus.Published"/> (PP7.12). A post already live, or already on its way, keeps its status while its new
/// revision is built, because its readers still see the version before.
/// </para>
/// </summary>
internal static class PostPublishing
{
    /// <summary>Whether readers see the post, or will once its page is built: a publish of the same words then changes nothing.</summary>
    public static bool IsPublished(PostStatus status) => status is PostStatus.Published or PostStatus.Publishing;

    /// <summary>The status a publish leaves the post in.</summary>
    public static PostStatus AfterPublish(PostStatus status) => status switch
    {
        PostStatus.Published => PostStatus.Published,
        PostStatus.Draft or PostStatus.Scheduled or PostStatus.Unpublished or PostStatus.Publishing => PostStatus.Publishing,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Not a post status."),
    };

    /// <summary>
    /// Moves the post as a publish does: its status, no time to publish later (a publish now overrides one), its
    /// "published on" date, which is set once, at its first publish, and kept through taking down and publishing again, and
    /// out of review (PP5.17).
    /// Its words and its place in the list (<see cref="Post.UpdatedAt"/>) are not touched: publishing is not an edit.
    /// </summary>
    /// <param name="post">The post, as read under its lock.</param>
    /// <param name="now">The publish's time.</param>
    /// <param name="material">
    /// Whether this publish shows readers a material change from the revision they were last shown (<see cref="IsMaterial"/>),
    /// which moves the post's "Updated on" date (POST-007; PP5.15).
    /// </param>
    public static void Publish(Post post, DateTimeOffset now, bool material)
    {
        ArgumentNullException.ThrowIfNull(post);
        post.Status = AfterPublish(post.Status);
        post.ScheduledAt = null;
        post.FirstPublishedAt ??= now;

        // Published, so no longer waiting for a reviewer (PP5.17): an approval, an Editor's publish, or a schedule's time come.
        PostReview.Clear(post);
        if (material)
        {
            post.UpdatedOn = now;
        }
    }

    /// <summary>
    /// Whether <paramref name="next"/> shows readers a material change from <paramref name="previous"/>, the published revision
    /// they were last shown (POST-007; PP5.15): a change to what a reader reads on the post's page - its title, its summary,
    /// its body, or a recipe its cards show (a recipe re-frozen unchanged keeps its revision, so a new one is a change). A new
    /// address, search-result wording, a canonical address, or filing alone is not one: the page a reader reads says the same.
    /// Nor is a new featured or pinnable image, or new words for one (PP6.1b, owner-approved): a photo changed is not the
    /// post changed, and "Updated on" promises readers new words. A photo changed in the body is, because the body is.
    /// A first publish has nothing to differ from, so it is never one; "Updated on" begins at the first change after it.
    /// </summary>
    public static bool IsMaterial(PublishedPostSnapshot? previous, PublishedPostSnapshot next)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (previous is null)
        {
            return false;
        }

        var before = previous.Words;
        var after = next.Words;
        return !string.Equals(before.Title, after.Title, StringComparison.Ordinal)
            || !string.Equals(before.Excerpt, after.Excerpt, StringComparison.Ordinal)
            || !string.Equals(BlockDocumentJson.Write(before.Body), BlockDocumentJson.Write(after.Body), StringComparison.Ordinal)
            || !previous.Recipes.SequenceEqual(next.Recipes);
    }

    /// <summary>Whether the post can be taken down: only one readers are shown, or are about to be.</summary>
    public static bool CanUnpublish(PostStatus status) => IsPublished(status);

    /// <summary>Moves the post as taking it down does. Its "published on" date is kept, for when it is published again.</summary>
    public static void Unpublish(Post post)
    {
        ArgumentNullException.ThrowIfNull(post);
        post.Status = PostStatus.Unpublished;
    }

    /// <summary>
    /// Whether <paramref name="next"/> is a publish of exactly what <paramref name="previous"/>, an earlier published revision
    /// read back in whatever format it was written in, already shows. Both are written in today's format and their bytes
    /// compared, so a revision from before a format existed is still a repeat of the same post published again unchanged.
    /// </summary>
    public static bool IsRepeat(PublishedPostSnapshot previous, PostSnapshotDocument next)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);
        return PostRevisionRules.IsRepeat(PostSnapshotJson.WritePublished(previous).Hash, next.Hash);
    }

    /// <summary>
    /// What a published revision freezes: the post's words, its filing as it stands, the recipe revisions frozen for its
    /// cards in the order a reader meets the cards, the photos its body names, and its featured and pinnable images (PP6.1b).
    /// Null when a card names a recipe that was not frozen - one the blog does not have - which a publish refuses at the card
    /// rather than freezing a post short of it.
    /// </summary>
    public static PublishedPostSnapshot? Snapshot(
        PostSnapshot words,
        PostImages images,
        IReadOnlyList<PostTermRef> categories,
        IReadOnlyList<PostTermRef> tags,
        IReadOnlyList<RecipePublishedForPost> recipes)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(images);
        ArgumentNullException.ThrowIfNull(recipes);
        var frozen = recipes.ToDictionary(r => r.Readiness.Id.Value, r => r.Revision.Id.Value);
        var pinned = new List<PublishedRecipe>();
        foreach (var recipe in BlockReferences.Recipes(words.Body))
        {
            if (!frozen.TryGetValue(recipe, out var revision))
            {
                return null;
            }

            pinned.Add(new PublishedRecipe(recipe, revision));
        }

        return new PublishedPostSnapshot(words, categories, tags, pinned, BlockReferences.Media(words.Body), images);
    }
}
