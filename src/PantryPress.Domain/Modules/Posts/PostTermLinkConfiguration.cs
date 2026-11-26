using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts;

/// <summary>
/// The post terms join table (PP5.5), keyed by <c>(SiteId, PostId, PostTermId)</c>: a post names each word once. Both
/// sides are referred to by site and id, so the database refuses a row under another site's post or another site's word,
/// and each row goes with whichever of the two is removed - a post deleted takes its filing with it, and a category
/// removed comes off its posts (<c>Cascade</c> on both, from two unrelated tables, so there is no cascade cycle).
/// </summary>
internal sealed class PostTermLinkConfiguration : IEntityTypeConfiguration<PostTermLink>
{
    public const string TableName = "PostTermLinks";
    public const string PositionConstraintName = "CK_PostTermLinks_Position";

    /// <summary>The posts filed under one word, which is how a removal finds them.</summary>
    public const string TermIndexName = "IX_PostTermLinks_Term";

    public void Configure(EntityTypeBuilder<PostTermLink> builder)
    {
        builder.ToTable(
            TableName,
            table => table.HasCheckConstraint(PositionConstraintName, $"[{nameof(PostTermLink.Position)}] >= 0"));

        builder.HasKey(l => new { l.SiteId, l.PostId, l.PostTermId });
        builder.Property(l => l.PostId).HasConversion(id => id.Value, value => new PostId(value));
        builder.Property(l => l.PostTermId).HasConversion(id => id.Value, value => new PostTermId(value));

        builder.HasOne<Post>()
            .WithMany()
            .HasForeignKey(l => new { l.SiteId, l.PostId })
            .HasPrincipalKey(p => new { p.SiteId, p.Id })
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<PostTerm>()
            .WithMany()
            .HasForeignKey(l => new { l.SiteId, l.PostTermId })
            .HasPrincipalKey(t => new { t.SiteId, t.Id })
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(l => new { l.SiteId, l.PostTermId }).HasDatabaseName(TermIndexName);
    }
}
