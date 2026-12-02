using PantryPress.Domain.Managers.Tenancy;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts;

/// <summary>
/// A blog post as its blogger edits it (POST-004; PP5.3). Site-owned and private (PP-D06): the global filter and the save's
/// stamp keep it to its site. This is the working copy, which page data never reads (ARCH-004); what a reader sees comes
/// from an immutable published revision (PP-D04, PP5.14), so a published post keeps being edited here without a reader
/// seeing a word of it until it is published again.
/// <para>
/// Categories and tags are rows of their own (PP5.5). The featured and pinnable images (PP6.1b) are photo ids with this
/// post's words for each, checked as the site's own through the media library's contract where a save is made, as the
/// body's photos are (PP6.1a) - never a foreign key, because a module never names another's entities. Like the byline and
/// the filing they are not in a draft revision's words, so history neither keeps nor restores them; a published revision
/// freezes them (PP5.14).
/// </para>
/// </summary>
public sealed class Post : ISiteOwned
{
    /// <summary>
    /// What a new post holds before anything is written: one empty paragraph, which is what the editor shows (an empty
    /// document is not one the schema allows). Written once, by the canonical writer like every other body.
    /// </summary>
    public static readonly string EmptyBody = BlockDocumentJson.Write(new BlockDocument([new ParagraphBlock([])]));

    public PostId Id { get; init; }

    /// <summary>Stamped by the save from the request's site; never set in code (tenancy.md rule 3).</summary>
    public SiteId SiteId { get; private set; }

    /// <summary>As the blogger wrote it, never trimmed.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// The post's address on its site, <c>/{slug}/</c> (POST-007): unique among the site's posts, drafts included, so a
    /// clash is a save's answer, never a reader's. Which words the site's own routes keep for themselves is the save's to
    /// check (PP5.6, PP8). Changing a published post's slug leaves a redirect behind (PP5.15).
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>Plain text, as the blogger wrote it: the summary archives and cards show.</summary>
    public string? Excerpt { get; set; }

    /// <summary>
    /// The post's content: a block document (POST-002) in the canonical form <see cref="BlockDocumentJson"/> writes, and
    /// nothing else - never the bytes a request sent (PP5.2). Set only through <see cref="SetBody"/>.
    /// </summary>
    public string Body { get; private set; } = EmptyBody;

    /// <summary>
    /// The member the post is by: its byline, and whose post it is, so an Author sees and changes only their own (SITE-010;
    /// PP5.6). None for a post no person wrote in the editor (the publishing API, an import) until one is chosen. That the
    /// account is one of the site's members is the save's to check. No foreign key to accounts, because a module never
    /// names another's entities; erasing an account clears it (PP19.11a).
    /// </summary>
    public AccountId? AuthorAccountId { get; set; }

    /// <summary>The title for search results and shares, when it differs from <see cref="Title"/>.</summary>
    public string? SeoTitle { get; set; }

    public string? MetaDescription { get; set; }

    /// <summary>
    /// An absolute <c>https:</c> or <c>http:</c> address to name as the page's canonical one instead of its own, for a post
    /// first published elsewhere. The save checks it as a link (PP5.6); the table checks its scheme.
    /// </summary>
    public string? CanonicalUrl { get; set; }

    /// <summary>
    /// The featured image (POST-004; PP6.1b): a photo of the site's library, by id, with no foreign key. Set and cleared with
    /// <see cref="FeaturedImageAlt"/>, never one without the other; both through <see cref="SetImages"/>.
    /// </summary>
    public MediaAssetId? FeaturedImageId { get; private set; }

    /// <summary>This post's words for its featured image, exactly as written; empty for none, and null with no image.</summary>
    public string? FeaturedImageAlt { get; private set; }

    /// <summary>The pinnable image, 2:3, for Pinterest (POST-004; PP6.1b), as <see cref="FeaturedImageId"/>.</summary>
    public MediaAssetId? PinnableImageId { get; private set; }

    /// <summary>This post's words for its pinnable image, which Pinterest shows with it; as <see cref="FeaturedImageAlt"/>.</summary>
    public string? PinnableImageAlt { get; private set; }

    /// <summary>What readers see of it (<see cref="PostStatus"/>). Only publishing, scheduling, and unpublishing move it.</summary>
    public PostStatus Status { get; set; }

    /// <summary>When a scheduled post publishes, as an instant (PP5.16); set exactly while it is scheduled.</summary>
    public DateTimeOffset? ScheduledAt { get; set; }

    /// <summary>
    /// When the post first went live (PP5.14): its "published on" date, kept through unpublishing and republishing. None
    /// for a draft; always one once it has been published. An imported post lands as a draft (IMP-004), so it holds no date
    /// here until it is first published, when publishing may set the date it first went live elsewhere (PP20). That is why
    /// this may come before <see cref="CreatedAt"/>, and nothing here checks the two against each other.
    /// </summary>
    public DateTimeOffset? FirstPublishedAt { get; set; }

    /// <summary>
    /// When readers were last shown a material change (POST-007; PP5.15): the post's "Updated on" date and its
    /// <c>dateModified</c>. None until a publish of a post already published changes what a reader reads on its page - its
    /// title, summary, body, or a recipe its cards show (<c>PostPublishing.IsMaterial</c>); a new address, search wording,
    /// or filing alone does not move it. Kept on the row, like <see cref="FirstPublishedAt"/>, rather than in the published
    /// snapshot, whose hash must depend on the words alone.
    /// </summary>
    public DateTimeOffset? UpdatedOn { get; set; }

    /// <summary>
    /// When the blogger deleted it (PP5.6), or none for a post that is not in the trash. A post is never removed from the
    /// table: its history is append-only and never rewritten (PP-D04), so deleting one hides it and releases its address
    /// instead - <c>UX_Posts_Slug</c> counts only posts that are not deleted, so the address is free for another post and
    /// putting this one back asks for it again. Only a post no reader sees is deleted, a <see cref="PostStatus.Draft"/> or
    /// an <see cref="PostStatus.Unpublished"/> one; a post published or on its way is unpublished first (PP5.14).
    /// </summary>
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>
    /// Where the post stands with the blog's reviewers (POST-010; PP5.17): its own column, never a status, so readers see
    /// what <see cref="Status"/> says while it waits. Only submitting, approving, returning, and what takes a post out of
    /// review - a publish, a schedule, deleting it - move it (<c>PostReview</c>); a save never does.
    /// </summary>
    public PostReviewState ReviewState { get; set; }

    /// <summary>
    /// What the reviewer wrote when they sent the post back, exactly as written, never trimmed; none unless the post is
    /// <see cref="PostReviewState.Returned"/>, and none when they wrote nothing. Plain text, read only by the blog's members.
    /// </summary>
    public string? ReviewNote { get; set; }

    /// <summary>When <see cref="ReviewState"/> last moved: set exactly while the post is submitted or returned.</summary>
    public DateTimeOffset? ReviewChangedAt { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>The concurrency token: the database moves it on every update, and a save from a stale read fails.</summary>
    public byte[] Version { get; set; } = [];

    /// <summary>Keeps <paramref name="document"/> as the body, in its canonical form.</summary>
    public void SetBody(BlockDocument document) => Body = BlockDocumentJson.Write(document);

    /// <summary>Keeps <paramref name="images"/> as the featured and pinnable images, each id with its words.</summary>
    internal void SetImages(PostImages images)
    {
        ArgumentNullException.ThrowIfNull(images);
        (FeaturedImageId, FeaturedImageAlt) = Columns(images.Featured);
        (PinnableImageId, PinnableImageAlt) = Columns(images.Pinnable);

        static (MediaAssetId?, string?) Columns(PostImage? image) =>
            image is null ? (null, null) : (new MediaAssetId(image.MediaId), image.Alt);
    }

    /// <summary>The featured and pinnable images as the row holds them.</summary>
    internal PostImages Images() => new(
        Image(FeaturedImageId, FeaturedImageAlt),
        Image(PinnableImageId, PinnableImageAlt));

    // The table holds an id and its words together or neither (CK_Posts_FeaturedImage, CK_Posts_PinnableImage).
    private static PostImage? Image(MediaAssetId? id, string? alt) => id is { } value ? new PostImage(value.Value, alt ?? string.Empty) : null;
}
