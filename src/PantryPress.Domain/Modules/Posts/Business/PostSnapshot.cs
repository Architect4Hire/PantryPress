using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// A post's words as one value (POST-003, POST-004; PP5.4): what a revision freezes, what a comparison reads, and what a
/// restore puts back. Every text is the blogger's own, exactly as stored.
/// <para>
/// What is left out is left out on purpose. No account data (PP5.3): who a post is by belongs to the post, and erasing an
/// account (PP19.11a) must never have to reach an append-only row. No status, schedule, or publish time: those say where a
/// post is now, not what it said. No version or timestamps: the revision row carries its own. The filing, the pinned recipes,
/// and the photos are a published revision's alone (<see cref="PublishedPostSnapshot"/>, PP5.14), and so are the featured and
/// pinnable images (PP6.1b): these words' format never moves, so a save of an image alone keeps no revision.
/// </para>
/// Written and read only by <see cref="PostSnapshotJson"/>.
/// </summary>
internal sealed record PostSnapshot(
    PostId Id,
    string Title,
    string Slug,
    string? Excerpt,
    string? SeoTitle,
    string? MetaDescription,
    string? CanonicalUrl,
    BlockDocument Body)
{
    /// <summary>
    /// The post as a save means it, built from the edit and the address the save settled on, without touching the row:
    /// exactly what <see cref="Of(Post)"/> would give once the edit had been written. So a save can tell whether it would
    /// change anything before it changes anything, and a refused save leaves the row as it found it.
    /// </summary>
    public static PostSnapshot Of(PostId id, PostEdit edit, string slug)
    {
        ArgumentNullException.ThrowIfNull(edit);
        return new PostSnapshot(
            id,
            edit.Title,
            slug,
            edit.Excerpt,
            edit.SeoTitle,
            edit.MetaDescription,
            edit.CanonicalUrl,
            edit.Body);
    }

    /// <summary>
    /// The post as it stands, read from its row. The body is the canonical JSON the row holds, read back through the schema
    /// that wrote it, so a snapshot of an unchanged post is byte for byte the same every time.
    /// </summary>
    public static PostSnapshot Of(Post post)
    {
        ArgumentNullException.ThrowIfNull(post);
        return new PostSnapshot(
            post.Id,
            post.Title,
            post.Slug,
            post.Excerpt,
            post.SeoTitle,
            post.MetaDescription,
            post.CanonicalUrl,
            BlockDocumentJson.Read(post.Body));
    }
}

/// <summary>
/// A snapshot as a revision stores it: the canonical JSON, and the SHA-256 of its UTF-8 bytes.
/// <para>
/// The hash is of the post's words alone - the snapshot carries no site - so two sites whose posts say the same thing hold
/// the same hash. It is only ever compared with a revision of the same post, read through the site filter, so it names
/// nothing across sites and is in no contract. It is not a key: anything keyed by it owes
/// <c>SiteCacheKey.For(ISiteContext, …)</c> (tenancy.md rule 8).
/// </para>
/// </summary>
internal sealed record PostSnapshotDocument(string Json, byte[] Hash);

/// <summary>
/// What a published revision freezes (PP5.14; PP-D04, ARCH-004): the post's words, and everything beside them that its page
/// is built from, so the build reads only published revisions and never the working copy. Written and read only by
/// <see cref="PostSnapshotJson"/>, in its published format.
/// <para>
/// The filing holds each word's name and address as they were at the publish, in the blogger's order; a word renamed later
/// changes the post's page at its next publish. The recipes are the published revisions frozen with the post, one per card
/// in the order a reader meets them. The photos are the ids the body names, in that order,
/// each the site's to use when the post was published (PP6.1a); revisions from before that hold ids nothing checked. The
/// featured and pinnable images, each with the post's words for it, as they stood at the publish (PP6.1b): checked as the
/// body's photos are, and none in a revision written before they existed. No account data, as in the words: who a post is
/// by belongs to the post (PP5.3).
/// </para>
/// </summary>
internal sealed record PublishedPostSnapshot(
    PostSnapshot Words,
    IReadOnlyList<PostTermRef> Categories,
    IReadOnlyList<PostTermRef> Tags,
    IReadOnlyList<PublishedRecipe> Recipes,
    IReadOnlyList<Guid> Media,
    PostImages Images);

/// <summary>A recipe card's recipe as a published revision pins it: the recipe, and the published revision of it readers see.</summary>
internal sealed record PublishedRecipe(Guid RecipeId, Guid RevisionId);
