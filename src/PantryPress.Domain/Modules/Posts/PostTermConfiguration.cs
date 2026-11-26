using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts;

/// <summary>
/// The post terms table (PP5.5): a site's categories and tags in one table, told apart by <c>Kind</c>. The site leads the
/// key, and the filter and stamp come from <c>ISiteOwned</c> by convention. No foreign key to the sites table, as with
/// posts: a module never names another's entities, and the stamp from a resolved site is what keeps a word's site real.
/// </summary>
internal sealed class PostTermConfiguration : IEntityTypeConfiguration<PostTerm>
{
    public const string TableName = "PostTerms";
    public const string KindConstraintName = "CK_PostTerms_Kind";
    public const string NameConstraintName = "CK_PostTerms_Name";
    public const string SlugShapeConstraintName = "CK_PostTerms_Slug_Shape";
    public const string DescriptionConstraintName = "CK_PostTerms_Description";
    public const string UpdatedAtConstraintName = "CK_PostTerms_UpdatedAt";

    /// <summary>One word per address on a site, per kind: a category and a tag may share a slug, two categories may not.</summary>
    public const string SlugIndexName = "UX_PostTerms_Slug";

    /// <summary>A kind's words in the order they are listed and paged (PP5.5).</summary>
    public const string NameIndexName = "IX_PostTerms_Kind_Name";

    /// <summary>
    /// Slugs compare byte for byte, as a post's do, so uniqueness never depends on the server's default collation.
    /// </summary>
    public const string BinaryCollation = PostConfiguration.BinaryCollation;

    /// <summary>
    /// Names are ordered and paged case- and accent-insensitively, the same collation the recipe list searches under, so
    /// the list's order, its keyset paging, and the index all agree whatever the server's default is.
    /// </summary>
    public const string NameCollation = "Latin1_General_100_CI_AI";

    public void Configure(EntityTypeBuilder<PostTerm> builder)
    {
        builder.ToTable(TableName, table =>
        {
            table.HasCheckConstraint(
                KindConstraintName,
                $"[{nameof(PostTerm.Kind)}] IN ({string.Join(", ", Enum.GetValues<PostTermKind>().Select(k => (int)k))})");

            table.HasCheckConstraint(NameConstraintName, NotBlank(nameof(PostTerm.Name)));

            // The same shape a post's slug has (PP5.3), at the same length: ASCII lower-case letters, digits, and single
            // hyphens inside. The column is nvarchar for the reason proved there - a code-page conversion turns a letter
            // outside ASCII into the one it resembles, so only Unicode lets this check see the letter actually sent. The
            // save still derives or checks a slug in .NET first.
            table.HasCheckConstraint(
                SlugShapeConstraintName,
                $"LEN([{nameof(PostTerm.Slug)}]) BETWEEN 1 AND {PostTermLimits.MaxSlugLength} "
                + $"AND [{nameof(PostTerm.Slug)}] NOT LIKE '%[^a-z0-9-]%' COLLATE {BinaryCollation} "
                + $"AND [{nameof(PostTerm.Slug)}] NOT LIKE '-%' AND [{nameof(PostTerm.Slug)}] NOT LIKE '%-' "
                + $"AND [{nameof(PostTerm.Slug)}] NOT LIKE '%--%'");

            table.HasCheckConstraint(DescriptionConstraintName, NotBlank(nameof(PostTerm.Description), nullable: true));
            table.HasCheckConstraint(UpdatedAtConstraintName, $"[{nameof(PostTerm.UpdatedAt)}] >= [{nameof(PostTerm.CreatedAt)}]");
        });

        builder.HasKey(t => new { t.SiteId, t.Id });
        builder.Property(t => t.Id).HasConversion(id => id.Value, value => new PostTermId(value)).ValueGeneratedNever();

        builder.Property(t => t.Name).HasMaxLength(PostTermLimits.MaxNameLength).UseCollation(NameCollation);
        builder.Property(t => t.Slug).HasMaxLength(PostTermLimits.MaxSlugLength).UseCollation(BinaryCollation);
        builder.Property(t => t.Description).HasMaxLength(PostTermLimits.MaxDescriptionLength);

        builder.Property(t => t.Version).IsRowVersion();

        // Led by the site like every site-owned index. The unique one is also how a slug is looked up before a save; the
        // second is the list's order, so a page is a seek and never a sort.
        builder.HasIndex(t => new { t.SiteId, t.Kind, t.Slug }).IsUnique().HasDatabaseName(SlugIndexName);
        builder.HasIndex(t => new { t.SiteId, t.Kind, t.Name }).HasDatabaseName(NameIndexName);
    }

    /// <summary>
    /// Text that is not empty and not only spaces. <c>LEN</c> ignores trailing spaces, so a value of spaces alone fails.
    /// Nothing is trimmed: the check only refuses, and what is stored is exactly what was written.
    /// </summary>
    private static string NotBlank(string column, bool nullable = false) =>
        nullable ? $"[{column}] IS NULL OR LEN([{column}]) > 0" : $"LEN([{column}]) > 0";
}
