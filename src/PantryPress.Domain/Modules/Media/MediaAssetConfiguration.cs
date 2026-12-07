using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.Domain.Modules.Media;

/// <summary>
/// The media assets table (PP6.1). The site leads the key, and the filter and stamp come from <c>ISiteOwned</c> by
/// convention. No foreign key to the sites table, as with posts: a module never names another's entities, and the stamp from
/// a resolved site is what keeps a photo's site real. The library's list brings its own index, led by the site (PP6.6), and
/// so does the storage an upload is measured against (PP6.8).
/// </summary>
internal sealed class MediaAssetConfiguration : IEntityTypeConfiguration<MediaAsset>
{
    public const string TableName = "MediaAssets";
    public const string FileNameConstraintName = "CK_MediaAssets_FileName";
    public const string TypeConstraintName = "CK_MediaAssets_Type";
    public const string SizeBytesConstraintName = "CK_MediaAssets_SizeBytes";
    public const string ContentHashConstraintName = "CK_MediaAssets_ContentHash";
    public const string OriginalBlobConstraintName = "CK_MediaAssets_OriginalBlob";
    public const string OriginalKeptConstraintName = "CK_MediaAssets_OriginalKept";
    public const string DimensionsConstraintName = "CK_MediaAssets_Dimensions";
    public const string TextConstraintName = "CK_MediaAssets_Text";
    public const string FocalPointConstraintName = "CK_MediaAssets_FocalPoint";
    public const string StatusConstraintName = "CK_MediaAssets_Status";
    public const string UpdatedAtConstraintName = "CK_MediaAssets_UpdatedAt";
    public const string ProblemConstraintName = "CK_MediaAssets_Problem";
    public const string EditVersionConstraintName = "CK_MediaAssets_EditVersion";

    /// <summary>The library's list (PP6.6): a site's photos, newest first, by when each was uploaded and then its id.</summary>
    public const string ListIndexName = "IX_MediaAssets_List";

    /// <summary>
    /// A site's storage (PP6.8): its photos by status, each carrying its size, so the sum an upload is measured against reads
    /// this index alone.
    /// </summary>
    public const string StorageIndexName = "IX_MediaAssets_Storage";

    /// <summary>The length of a SHA-256.</summary>
    public const int ContentHashLength = 32;

    /// <summary>Blob names compare byte for byte, so no check depends on the server's default collation.</summary>
    public const string BinaryCollation = "Latin1_General_100_BIN2";

    /// <summary>Two ids as text and the slash between them: every original's name is exactly this long.</summary>
    public const int OriginalBlobLength = 73;

    public void Configure(EntityTypeBuilder<MediaAsset> builder)
    {
        builder.ToTable(TableName, table =>
        {
            // A name to tell photos apart, never a path: neither slash can be in it.
            table.HasCheckConstraint(
                FileNameConstraintName,
                $"LEN([{nameof(MediaAsset.FileName)}]) > 0 "
                + $@"AND [{nameof(MediaAsset.FileName)}] NOT LIKE '%[/\]%' COLLATE {BinaryCollation}");

            // Listed one by one, so a value no code knows fails closed.
            table.HasCheckConstraint(
                TypeConstraintName,
                $"[{nameof(MediaAsset.Type)}] IN ({string.Join(", ", Enum.GetValues<MediaType>().Select(t => (int)t))})");
            table.HasCheckConstraint(
                StatusConstraintName,
                $"[{nameof(MediaAsset.Status)}] IN ({string.Join(", ", Enum.GetValues<MediaStatus>().Select(s => (int)s))})");

            table.HasCheckConstraint(SizeBytesConstraintName, $"[{nameof(MediaAsset.SizeBytes)}] >= 1");

            // Exactly a SHA-256. A fixed-length column would pad a short value, or a missing one, with zeros and keep it.
            table.HasCheckConstraint(
                ContentHashConstraintName,
                $"DATALENGTH([{nameof(MediaAsset.ContentHash)}]) = {ContentHashLength}");

            // Exactly this row's own site and id, spelled as ids are written: so no row can ever point at another site's
            // file, two photos never share one, and the file can be found again from the ids alone.
            table.HasCheckConstraint(
                OriginalBlobConstraintName,
                $"[{nameof(MediaAsset.OriginalBlob)}] IS NULL OR [{nameof(MediaAsset.OriginalBlob)}] = "
                + $"LOWER(CONVERT(nvarchar(36), [{nameof(MediaAsset.SiteId)}])) + N'/' "
                + $"+ LOWER(CONVERT(nvarchar(36), [{nameof(MediaAsset.Id)}])) COLLATE {BinaryCollation}");

            // An original is kept once the scan has passed it, and only then (PSEC-006).
            table.HasCheckConstraint(
                OriginalKeptConstraintName,
                $"([{nameof(MediaAsset.Status)}] IN ({(int)MediaStatus.Accepted}, {(int)MediaStatus.Ready}) "
                + $"AND [{nameof(MediaAsset.OriginalBlob)}] IS NOT NULL) "
                + $"OR ([{nameof(MediaAsset.Status)}] IN ({(int)MediaStatus.Staged}, {(int)MediaStatus.Rejected}) "
                + $"AND [{nameof(MediaAsset.OriginalBlob)}] IS NULL)");

            // A photo that may be used has both dimensions, and one that may not has neither.
            table.HasCheckConstraint(
                DimensionsConstraintName,
                $"([{nameof(MediaAsset.Status)}] = {(int)MediaStatus.Ready} "
                + $"AND [{nameof(MediaAsset.Width)}] IS NOT NULL AND [{nameof(MediaAsset.Width)}] >= 1 "
                + $"AND [{nameof(MediaAsset.Height)}] IS NOT NULL AND [{nameof(MediaAsset.Height)}] >= 1) "
                + $"OR ([{nameof(MediaAsset.Status)}] <> {(int)MediaStatus.Ready} "
                + $"AND [{nameof(MediaAsset.Width)}] IS NULL AND [{nameof(MediaAsset.Height)}] IS NULL)");

            // Nothing written is none, never blank: LEN ignores trailing spaces, so spaces alone are refused too. Nothing is
            // trimmed; the check only refuses, and what is stored is exactly what was written.
            table.HasCheckConstraint(
                TextConstraintName,
                string.Join(
                    " AND ",
                    new[] { nameof(MediaAsset.AltText), nameof(MediaAsset.Caption), nameof(MediaAsset.Credit) }
                        .Select(c => $"([{c}] IS NULL OR LEN([{c}]) > 0)")));

            table.HasCheckConstraint(
                FocalPointConstraintName,
                $"[{nameof(MediaAsset.FocalX)}] BETWEEN 0 AND {MediaLimits.FocalScale} "
                + $"AND [{nameof(MediaAsset.FocalY)}] BETWEEN 0 AND {MediaLimits.FocalScale}");

            // A refused photo's reason is a refusal's, and a ready photo's is one that leaves it unprepared; a photo on its way
            // has none. A photo refused before reasons were kept has none either (PP6.6).
            var refusals = Enum.GetValues<MediaProblem>().Where(MediaAsset.IsRefusal).Select(p => (int)p);
            var unprepared = Enum.GetValues<MediaProblem>().Where(p => !MediaAsset.IsRefusal(p)).Select(p => (int)p);
            table.HasCheckConstraint(
                ProblemConstraintName,
                $"[{nameof(MediaAsset.Problem)}] IS NULL "
                + $"OR ([{nameof(MediaAsset.Status)}] = {(int)MediaStatus.Rejected} "
                + $"AND [{nameof(MediaAsset.Problem)}] IN ({string.Join(", ", refusals)})) "
                + $"OR ([{nameof(MediaAsset.Status)}] = {(int)MediaStatus.Ready} "
                + $"AND [{nameof(MediaAsset.Problem)}] IN ({string.Join(", ", unprepared)}))");

            table.HasCheckConstraint(EditVersionConstraintName, $"[{nameof(MediaAsset.EditVersion)}] >= 0");

            table.HasCheckConstraint(
                UpdatedAtConstraintName,
                $"[{nameof(MediaAsset.UpdatedAt)}] >= [{nameof(MediaAsset.CreatedAt)}]");
        });

        builder.HasKey(m => new { m.SiteId, m.Id });
        builder.Property(m => m.Id).HasConversion(id => id.Value, value => new MediaAssetId(value)).ValueGeneratedNever();

        // What the original is never changes once the row is made, so a save that tries fails rather than writing it.
        Settled(builder.Property(m => m.FileName).HasMaxLength(MediaLimits.MaxFileNameLength));
        Settled(builder.Property(m => m.Type));
        Settled(builder.Property(m => m.SizeBytes));
        Settled(builder.Property(m => m.ContentHash).HasMaxLength(ContentHashLength));
        Settled(builder.Property(m => m.CreatedAt));

        builder.Property(m => m.OriginalBlob)
            .HasMaxLength(OriginalBlobLength)
            .UseCollation(BinaryCollation);
        builder.Property(m => m.AltText).HasMaxLength(MediaLimits.MaxAltTextLength);
        builder.Property(m => m.Caption).HasMaxLength(MediaLimits.MaxCaptionLength);
        builder.Property(m => m.Credit).HasMaxLength(MediaLimits.MaxCreditLength);

        // Who uploaded it is settled with the rest of what the photo is, except that erasing the account clears it (PP19.11a),
        // which that prompt does as a bulk update, past this rule, as with a recipe's maker.
        Settled(builder.Property(m => m.CreatedByAccountId)
            .HasConversion(id => id!.Value.Value, value => new AccountId(value)));

        builder.Property(m => m.Version).IsRowVersion();

        // Led by the site (tenancy.md rule 1); read backwards for newest first.
        builder.HasIndex(m => new { m.SiteId, m.CreatedAt, m.Id }).HasDatabaseName(ListIndexName);

        // Led by the site too; the counted statuses are sought within it, and the size is a key column, so it is read from
        // the index rather than looked up (a size never changes, so the index never moves for it). A key column rather than an
        // included one, because the domain names no provider's own index options.
        builder.HasIndex(m => new { m.SiteId, m.Status, m.SizeBytes }).HasDatabaseName(StorageIndexName);
    }

    private static void Settled(PropertyBuilder property) =>
        property.Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
}
