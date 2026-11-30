using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts;

/// <summary>
/// The redirects table (POST-007; PP5.15), which the redirect manager extends (PP8.9). A redirect refers to its post by
/// <c>(SiteId, PostId)</c>, so the database refuses one under another site's post, and it is <c>Restrict</c>: a post is
/// never removed, only put in the trash (PP5.6).
/// </summary>
internal sealed class PostRedirectConfiguration : IEntityTypeConfiguration<PostRedirect>
{
    public const string TableName = "Redirects";
    public const string FromSlugShapeConstraintName = "CK_Redirects_FromSlug_Shape";

    /// <summary>
    /// One redirect per post and old address: the post's own redirects, which only its publishes write, under its lock.
    /// Not unique by address alone, because two posts may each have left the same address at different times; which one
    /// a reader is sent to is the serving's to decide (PP8.9), and a post live there comes first.
    /// </summary>
    public const string PostIndexName = "UX_Redirects_Post";

    /// <summary>
    /// How an address is looked up by site: which addresses a derived one must pass over today, and the page build's read
    /// of a site's redirects later (PP8.9). Never a reader's request, which is served from page data and never reaches SQL.
    /// </summary>
    public const string FromSlugIndexName = "IX_Redirects_FromSlug";

    public void Configure(EntityTypeBuilder<PostRedirect> builder)
    {
        builder.ToTable(
            TableName,
            table => table.HasCheckConstraint(FromSlugShapeConstraintName, PostConfiguration.SlugShape(nameof(PostRedirect.FromSlug))));

        builder.HasKey(r => new { r.SiteId, r.Id });
        builder.Property(r => r.Id).HasConversion(id => id.Value, value => new PostRedirectId(value)).ValueGeneratedNever();
        builder.Property(r => r.PostId).HasConversion(id => id.Value, value => new PostId(value));
        builder.Property(r => r.FromSlug)
            .HasMaxLength(PostLimits.MaxSlugLength)
            .UseCollation(PostConfiguration.BinaryCollation);

        builder.HasOne<Post>()
            .WithMany()
            .HasForeignKey(r => new { r.SiteId, r.PostId })
            .HasPrincipalKey(p => new { p.SiteId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => new { r.SiteId, r.PostId, r.FromSlug }).IsUnique().HasDatabaseName(PostIndexName);
        builder.HasIndex(r => new { r.SiteId, r.FromSlug }).HasDatabaseName(FromSlugIndexName);
    }
}
