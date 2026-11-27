using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// A post's words as one value (POST-003, POST-004; PP5.4): what a revision freezes, what a comparison reads, and what a
/// restore puts back. Every text is the blogger's own, exactly as stored.
/// <para>
/// What is left out is left out on purpose. No account data (PP5.3): who a post is by belongs to the post, and erasing an
/// account (PP19.11a) must never have to reach an append-only row. No status, schedule, or publish time: those say where a
/// post is now, not what it said. No version or timestamps: the revision row carries its own. Categories and tags (PP5.5)
/// and the featured and pinnable images (PP6.1) do not exist yet and arrive under a new
/// <c>PostSnapshotJson.CurrentVersion</c>.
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
