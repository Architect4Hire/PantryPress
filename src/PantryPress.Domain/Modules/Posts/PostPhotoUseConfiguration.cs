using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts;

/// <summary>
/// The photo uses index (PP6.7), keyed by <c>(SiteId, PostId, MediaAssetId, Place)</c>: a post names a photo in each place
/// once. Read the other way by <see cref="PhotoIndexName"/>, led by the site, which is how a photo's uses are found. A post
/// removed takes its rows with it (<c>Cascade</c>); a photo has no key here to cascade from, so a deleted photo is never
/// named in a row the delete did not first find empty.
/// </summary>
internal sealed class PostPhotoUseConfiguration : IEntityTypeConfiguration<PostPhotoUse>
{
    public const string TableName = "PostPhotoUses";
    public const string PlaceConstraintName = "CK_PostPhotoUses_Place";

    /// <summary>The posts naming one photo, which is how a delete finds them.</summary>
    public const string PhotoIndexName = "IX_PostPhotoUses_Photo";

    public void Configure(EntityTypeBuilder<PostPhotoUse> builder)
    {
        builder.ToTable(
            TableName,
            table => table.HasCheckConstraint(
                PlaceConstraintName,
                $"[{nameof(PostPhotoUse.Place)}] IN ({string.Join(", ", Enum.GetValues<PostPhotoPlace>().Select(p => (int)p))})"));

        builder.HasKey(u => new { u.SiteId, u.PostId, u.MediaAssetId, u.Place });
        builder.Property(u => u.PostId).HasConversion(id => id.Value, value => new PostId(value));
        builder.Property(u => u.MediaAssetId).HasConversion(id => id.Value, value => new MediaAssetId(value));

        builder.HasOne<Post>()
            .WithMany()
            .HasForeignKey(u => new { u.SiteId, u.PostId })
            .HasPrincipalKey(p => new { p.SiteId, p.Id })
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(u => new { u.SiteId, u.MediaAssetId }).HasDatabaseName(PhotoIndexName);
    }
}
