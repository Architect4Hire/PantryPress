using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts;

/// <summary>
/// The post revisions table (PP5.4). A revision refers to its post by <c>(SiteId, PostId)</c>, so the database refuses one
/// under another site's post, and it is <c>Restrict</c>: a post that has a revision is archived, never deleted, and its
/// history never goes with it (PP5.6 owns the archive and what it does to a post's slug). The trigger, created by the
/// PostRevisions migration, refuses every update and delete in the database; declaring it keeps EF Core from using an
/// <c>OUTPUT</c> clause that a table with triggers cannot take.
/// </summary>
internal sealed class PostRevisionConfiguration : IEntityTypeConfiguration<PostRevision>
{
    public const string TableName = "PostRevisions";
    public const string ImmutableTriggerName = "TR_PostRevisions_Immutable";
    public const string NumberConstraintName = "CK_PostRevisions_Number";
    public const string KindConstraintName = "CK_PostRevisions_Kind";
    public const string SnapshotVersionConstraintName = "CK_PostRevisions_SnapshotVersion";
    public const string SnapshotConstraintName = "CK_PostRevisions_Snapshot";
    public const string NumberIndexName = "UX_PostRevisions_Number";
    public const string KindIndexName = "IX_PostRevisions_Kind";
    public const int ContentHashLength = 32;

    public void Configure(EntityTypeBuilder<PostRevision> builder)
    {
        builder.ToTable(TableName, table =>
        {
            table.HasTrigger(ImmutableTriggerName);
            table.HasCheckConstraint(NumberConstraintName, $"[{nameof(PostRevision.Number)}] >= 1");
            table.HasCheckConstraint(
                KindConstraintName,
                $"[{nameof(PostRevision.Kind)}] IN ({string.Join(", ", Enum.GetValues<PostRevisionKind>().Select(k => (int)k))})");
            table.HasCheckConstraint(SnapshotVersionConstraintName, $"[{nameof(PostRevision.SnapshotVersion)}] >= 1");

            // Only the canonical writer's output is stored (PP5.4); the table refuses anything that is not JSON at all.
            table.HasCheckConstraint(SnapshotConstraintName, $"ISJSON([{nameof(PostRevision.Snapshot)}]) = 1");
        });

        builder.HasKey(r => new { r.SiteId, r.Id });
        builder.Property(r => r.Id).HasConversion(id => id.Value, value => new PostRevisionId(value)).ValueGeneratedNever();
        builder.Property(r => r.PostId).HasConversion(id => id.Value, value => new PostId(value));
        builder.Property(r => r.ContentHash).HasMaxLength(ContentHashLength).IsFixedLength();

        builder.HasOne<Post>()
            .WithMany()
            .HasForeignKey(r => new { r.SiteId, r.PostId })
            .HasPrincipalKey(p => new { p.SiteId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // A post's history in order, one of each number, which is also how a page of it is read backwards; and its latest
        // of a kind, a backwards scan of the second.
        builder.HasIndex(r => new { r.SiteId, r.PostId, r.Number }).IsUnique().HasDatabaseName(NumberIndexName);
        builder.HasIndex(r => new { r.SiteId, r.PostId, r.Kind, r.Number }).HasDatabaseName(KindIndexName);
    }
}
