using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts;

/// <summary>
/// The posts table (PP5.3). The site leads the key, and the filter and stamp come from <c>ISiteOwned</c> by convention. No
/// foreign key to the sites table: a module never names another's entities, and a site is never deleted, only marked
/// deleted (PP2.2), so the stamp from a resolved site is what keeps a post's site real.
/// </summary>
internal sealed class PostConfiguration : IEntityTypeConfiguration<Post>
{
    public const string TableName = "Posts";
    public const string TitleConstraintName = "CK_Posts_Title";
    public const string SlugShapeConstraintName = "CK_Posts_Slug_Shape";
    public const string TextConstraintName = "CK_Posts_Text";
    public const string BodyConstraintName = "CK_Posts_Body";
    public const string CanonicalUrlConstraintName = "CK_Posts_CanonicalUrl";
    public const string StatusConstraintName = "CK_Posts_Status";
    public const string ScheduledAtConstraintName = "CK_Posts_ScheduledAt";
    public const string FirstPublishedAtConstraintName = "CK_Posts_FirstPublishedAt";
    public const string UpdatedAtConstraintName = "CK_Posts_UpdatedAt";
    public const string UpdatedOnConstraintName = "CK_Posts_UpdatedOn";
    public const string DeletedAtConstraintName = "CK_Posts_DeletedAt";
    public const string ReviewStateConstraintName = "CK_Posts_ReviewState";
    public const string ReviewConstraintName = "CK_Posts_Review";
    public const string FeaturedImageConstraintName = "CK_Posts_FeaturedImage";
    public const string PinnableImageConstraintName = "CK_Posts_PinnableImage";

    /// <summary>
    /// One post per address on a site, drafts included (POST-007), counting only the posts that are not deleted: a
    /// deleted post releases its address (PP5.6), because its row stays forever and a blogger must never be told an
    /// address is taken by a post they can no longer see.
    /// </summary>
    public const string SlugIndexName = "UX_Posts_Slug";

    /// <summary>The order the editor's list of posts is read in: most recently edited first, then by id (PP5.6).</summary>
    public const string ListIndexName = "IX_Posts_List";

    /// <summary>Counts only the posts that are not in the trash.</summary>
    public const string LiveSlugFilter = "[DeletedAt] IS NULL";

    /// <summary>
    /// Slugs and schemes compare byte for byte, so neither uniqueness nor a check depends on the server's default collation.
    /// </summary>
    public const string BinaryCollation = "Latin1_General_100_BIN2";

    private const string Https = "https://";
    private const string Http = "http://";

    public void Configure(EntityTypeBuilder<Post> builder)
    {
        builder.ToTable(TableName, table =>
        {
            table.HasCheckConstraint(TitleConstraintName, NotBlank(nameof(Post.Title)));

            // The shape a site's slug has (PP2.8), at a post's length: ASCII lower-case letters, digits, and single
            // hyphens inside. The column is nvarchar, unlike the site slug's varchar: a code-page conversion turns a letter
            // outside ASCII into the one it resembles (a full-width "a", "ā", and "ı" all became ASCII letters, proved
            // against the server in PP5.3), so only Unicode lets this check see, and refuse, the letter actually sent. The
            // save still checks a slug is ASCII first (PP5.6).
            table.HasCheckConstraint(SlugShapeConstraintName, SlugShape(nameof(Post.Slug)));

            table.HasCheckConstraint(
                TextConstraintName,
                string.Join(
                    " AND ",
                    new[] { nameof(Post.Excerpt), nameof(Post.SeoTitle), nameof(Post.MetaDescription) }
                        .Select(c => $"({NotBlank(c, nullable: true)})")));

            // Only the canonical writer's output is stored (PP5.2); the table refuses anything that is not JSON at all.
            table.HasCheckConstraint(BodyConstraintName, $"ISJSON([{nameof(Post.Body)}]) = 1");

            // An absolute web address, spelled exactly, with something after the scheme. The rest is the save's (PP5.6).
            table.HasCheckConstraint(
                CanonicalUrlConstraintName,
                $"[{nameof(Post.CanonicalUrl)}] IS NULL "
                + $"OR (LEN([{nameof(Post.CanonicalUrl)}]) > {Https.Length} "
                + $"AND LEFT([{nameof(Post.CanonicalUrl)}], {Https.Length}) = '{Https}' COLLATE {BinaryCollation}) "
                + $"OR (LEN([{nameof(Post.CanonicalUrl)}]) > {Http.Length} "
                + $"AND LEFT([{nameof(Post.CanonicalUrl)}], {Http.Length}) = '{Http}' COLLATE {BinaryCollation})");

            table.HasCheckConstraint(
                StatusConstraintName,
                $"[{nameof(Post.Status)}] IN ({string.Join(", ", Enum.GetValues<PostStatus>().Select(s => (int)s))})");

            // A time to publish goes with a scheduled post, and only with one.
            table.HasCheckConstraint(
                ScheduledAtConstraintName,
                $"([{nameof(Post.Status)}] = {(int)PostStatus.Scheduled} AND [{nameof(Post.ScheduledAt)}] IS NOT NULL) "
                + $"OR ([{nameof(Post.Status)}] <> {(int)PostStatus.Scheduled} AND [{nameof(Post.ScheduledAt)}] IS NULL)");

            // A draft has never been published; a publishing, published, or unpublished post has (PP5.14 sets the date when
            // a post is first published, before its page is built). A scheduled one may be either: a first publish to come,
            // or an unpublished post set to come back.
            table.HasCheckConstraint(
                FirstPublishedAtConstraintName,
                $"([{nameof(Post.Status)}] = {(int)PostStatus.Draft} AND [{nameof(Post.FirstPublishedAt)}] IS NULL) "
                + $"OR ([{nameof(Post.Status)}] IN ({(int)PostStatus.Publishing}, {(int)PostStatus.Published}, {(int)PostStatus.Unpublished}) "
                + $"AND [{nameof(Post.FirstPublishedAt)}] IS NOT NULL) "
                + $"OR [{nameof(Post.Status)}] = {(int)PostStatus.Scheduled}");

            table.HasCheckConstraint(UpdatedAtConstraintName, $"[{nameof(Post.UpdatedAt)}] >= [{nameof(Post.CreatedAt)}]");

            // "Updated on" follows a republish of a post already published (PP5.15), so it is never before it first went
            // live, and a post never published has none.
            table.HasCheckConstraint(
                UpdatedOnConstraintName,
                $"[{nameof(Post.UpdatedOn)}] IS NULL "
                + $"OR ([{nameof(Post.FirstPublishedAt)}] IS NOT NULL AND [{nameof(Post.UpdatedOn)}] >= [{nameof(Post.FirstPublishedAt)}])");

            // A post in the trash was deleted after it was made, and no reader saw it then: it was a draft, or a post taken
            // down first (PP5.6, PP5.14). Nothing moves the status of a post in the trash, so the two can never disagree.
            table.HasCheckConstraint(
                DeletedAtConstraintName,
                $"[{nameof(Post.DeletedAt)}] IS NULL "
                + $"OR ([{nameof(Post.DeletedAt)}] >= [{nameof(Post.CreatedAt)}] "
                + $"AND [{nameof(Post.Status)}] IN ({(int)PostStatus.Draft}, {(int)PostStatus.Unpublished}))");

            // Listed one by one, as the status is, so a state no code knows fails closed (PP5.3's hand-off).
            table.HasCheckConstraint(
                ReviewStateConstraintName,
                $"[{nameof(Post.ReviewState)}] IN ({string.Join(", ", Enum.GetValues<PostReviewState>().Select(s => (int)s))})");

            // A post waiting for review, or sent back, says since when, and only such a post does; a note goes only with one
            // sent back, and is never blank. A post set for later or in the trash waits for no one (PP5.17): scheduling and
            // deleting take a post out of review.
            table.HasCheckConstraint(
                ReviewConstraintName,
                $"(([{nameof(Post.ReviewState)}] = {(int)PostReviewState.None} AND [{nameof(Post.ReviewChangedAt)}] IS NULL) "
                + $"OR ([{nameof(Post.ReviewState)}] <> {(int)PostReviewState.None} AND [{nameof(Post.ReviewChangedAt)}] IS NOT NULL "
                + $"AND [{nameof(Post.Status)}] <> {(int)PostStatus.Scheduled} AND [{nameof(Post.DeletedAt)}] IS NULL)) "
                + $"AND ([{nameof(Post.ReviewNote)}] IS NULL "
                + $"OR ([{nameof(Post.ReviewState)}] = {(int)PostReviewState.Returned} AND LEN([{nameof(Post.ReviewNote)}]) > 0))");

            // A featured or pinnable image is a photo and the post's words for it, together or not at all (PP6.1b); the words
            // may be empty, and the id is never nobody's. Whose photo it is, is the save's to ask (PP6.1a): no foreign key.
            table.HasCheckConstraint(
                FeaturedImageConstraintName,
                Image(nameof(Post.FeaturedImageId), nameof(Post.FeaturedImageAlt)));
            table.HasCheckConstraint(
                PinnableImageConstraintName,
                Image(nameof(Post.PinnableImageId), nameof(Post.PinnableImageAlt)));
        });

        builder.HasKey(p => new { p.SiteId, p.Id });
        builder.Property(p => p.Id).HasConversion(id => id.Value, value => new PostId(value)).ValueGeneratedNever();

        builder.Property(p => p.Title).HasMaxLength(PostLimits.MaxTitleLength);
        builder.Property(p => p.Slug)
            .HasMaxLength(PostLimits.MaxSlugLength)
            .UseCollation(BinaryCollation);
        builder.Property(p => p.Excerpt).HasMaxLength(PostLimits.MaxExcerptLength);
        builder.Property(p => p.Body);
        builder.Property(p => p.SeoTitle).HasMaxLength(PostLimits.MaxSeoTitleLength);
        builder.Property(p => p.MetaDescription).HasMaxLength(PostLimits.MaxMetaDescriptionLength);
        builder.Property(p => p.CanonicalUrl).HasMaxLength(PostLimits.MaxCanonicalUrlLength);
        builder.Property(p => p.ReviewNote).HasMaxLength(PostLimits.MaxReviewNoteLength);

        builder.Property(p => p.AuthorAccountId)
            .HasConversion(id => id!.Value.Value, value => new AccountId(value));

        builder.Property(p => p.FeaturedImageId)
            .HasConversion(id => id!.Value.Value, value => new MediaAssetId(value));
        builder.Property(p => p.FeaturedImageAlt).HasMaxLength(BlockDocumentLimits.MaxAltLength);
        builder.Property(p => p.PinnableImageId)
            .HasConversion(id => id!.Value.Value, value => new MediaAssetId(value));
        builder.Property(p => p.PinnableImageAlt).HasMaxLength(BlockDocumentLimits.MaxAltLength);

        builder.Property(p => p.Version).IsRowVersion();

        // Led by the site like every site-owned index; the unique one is also how a slug is looked up. It is filtered on
        // the posts that are not deleted, so two deleted posts may share an address and a live post may take one back.
        builder.HasIndex(p => new { p.SiteId, p.Slug })
            .IsUnique()
            .HasFilter(LiveSlugFilter)
            .HasDatabaseName(SlugIndexName);

        // The list's own order, so a page of it is a seek on this index rather than a sort of the site's posts. Not
        // filtered: the trash is read through the same index, and the editor's filters narrow the page after the seek.
        builder.HasIndex(p => new { p.SiteId, p.UpdatedAt, p.Id }).HasDatabaseName(ListIndexName);
    }

    /// <summary>
    /// The shape a post's address has, checked by the table holding it: ASCII lower-case letters, digits, and single
    /// hyphens inside, at a post address's length - the posts table's slug and a redirect's old address alike (PP5.15).
    /// </summary>
    internal static string SlugShape(string column) =>
        $"LEN([{column}]) BETWEEN 1 AND {PostLimits.MaxSlugLength} "
        + $"AND [{column}] NOT LIKE '%[^a-z0-9-]%' COLLATE {BinaryCollation} "
        + $"AND [{column}] NOT LIKE '-%' AND [{column}] NOT LIKE '%-' AND [{column}] NOT LIKE '%--%'";

    /// <summary>An image's id and its words, both or neither, and an id that is not the empty one.</summary>
    private static string Image(string id, string alt) =>
        $"([{id}] IS NULL AND [{alt}] IS NULL) "
        + $"OR ([{id}] IS NOT NULL AND [{id}] <> '{Guid.Empty:D}' AND [{alt}] IS NOT NULL)";

    /// <summary>
    /// Text that is not empty and not only spaces. <c>LEN</c> ignores trailing spaces, so a value of spaces alone fails.
    /// Nothing is trimmed: the check only refuses, and what is stored is exactly what was written.
    /// </summary>
    private static string NotBlank(string column, bool nullable = false) =>
        nullable ? $"[{column}] IS NULL OR LEN([{column}]) > 0" : $"LEN([{column}]) > 0";
}
