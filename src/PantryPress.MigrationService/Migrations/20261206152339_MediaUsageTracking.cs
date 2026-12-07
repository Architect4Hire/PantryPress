using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PantryPress.MigrationService.Migrations
{
    /// <inheritdoc />
    public partial class MediaUsageTracking : Migration
    {
        /// <summary>
        /// Where every post's working copy names a photo (PP6.7), read exactly as a save reads it rather than matched in text:
        /// the two image columns, then each top-level image and gallery of the canonical body - a photo is a top-level block
        /// alone (a callout holds paragraphs and lists, POST-002) - the trash included. UNION keeps one row a place, as the key
        /// asks. A body whose id does not convert fails the migration rather than leave a use out. Columns: SiteId, PostId,
        /// MediaAssetId, Place.
        /// </summary>
        internal const string WorkingCopyUses =
            """
            SELECT [SiteId], [Id] AS [PostId], [FeaturedImageId] AS [MediaAssetId], 1 AS [Place]
            FROM [Posts] WHERE [FeaturedImageId] IS NOT NULL
            UNION
            SELECT [SiteId], [Id], [PinnableImageId], 2 FROM [Posts] WHERE [PinnableImageId] IS NOT NULL
            UNION
            SELECT p.[SiteId], p.[Id], CONVERT(uniqueidentifier, photo.[MediaId]), 3
            FROM [Posts] AS p
            CROSS APPLY OPENJSON(p.[Body], '$.doc.content')
                WITH ([Type] nvarchar(32) '$.type', [Attrs] nvarchar(max) '$.attrs' AS JSON) AS block
            CROSS APPLY (
                SELECT JSON_VALUE(block.[Attrs], '$.mediaId') AS [MediaId] WHERE block.[Type] = N'image'
                UNION ALL
                SELECT JSON_VALUE(image.[value], '$.mediaId') FROM OPENJSON(block.[Attrs], '$.images') AS image
                WHERE block.[Type] = N'gallery'
            ) AS photo
            WHERE photo.[MediaId] IS NOT NULL
            """;

        /// <summary>
        /// What each live post (Published 2, Publishing 4) shows readers (PP6.7): its latest published revision (Kind 2) - the
        /// body's photos (format 2 and 3's <c>media</c>) and format 3's two images - each photo once, as Published (4). Columns
        /// as <see cref="WorkingCopyUses"/>.
        /// </summary>
        internal const string PublishedUses =
            """
            SELECT DISTINCT p.[SiteId], p.[Id] AS [PostId], CONVERT(uniqueidentifier, shown.[MediaId]) AS [MediaAssetId], 4 AS [Place]
            FROM [Posts] AS p
            CROSS APPLY (
                SELECT TOP (1) r.[Snapshot] FROM [PostRevisions] AS r
                WHERE r.[SiteId] = p.[SiteId] AND r.[PostId] = p.[Id] AND r.[Kind] = 2
                ORDER BY r.[Number] DESC
            ) AS latest
            CROSS APPLY (
                SELECT m.[value] AS [MediaId] FROM OPENJSON(latest.[Snapshot], '$.media') AS m
                UNION ALL SELECT JSON_VALUE(latest.[Snapshot], '$.featuredImage.mediaId')
                UNION ALL SELECT JSON_VALUE(latest.[Snapshot], '$.pinnableImage.mediaId')
            ) AS shown
            WHERE p.[Status] IN (2, 4) AND shown.[MediaId] IS NOT NULL
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FocalMovedAt",
                table: "MediaAssets",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PostPhotoUses",
                columns: table => new
                {
                    SiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PostId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MediaAssetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Place = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostPhotoUses", x => new { x.SiteId, x.PostId, x.MediaAssetId, x.Place });
                    table.CheckConstraint("CK_PostPhotoUses_Place", "[Place] IN (1, 2, 3, 4)");
                    table.ForeignKey(
                        name: "FK_PostPhotoUses_Posts_SiteId_PostId",
                        columns: x => new { x.SiteId, x.PostId },
                        principalTable: "Posts",
                        principalColumns: new[] { "SiteId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PostPhotoUses_Photo",
                table: "PostPhotoUses",
                columns: new[] { "SiteId", "MediaAssetId" });

            // The index starts as everything the site's posts already name (PP6.7): WorkingCopyUses, then PublishedUses.
            migrationBuilder.Sql(
                $"INSERT INTO [PostPhotoUses] ([SiteId], [PostId], [MediaAssetId], [Place]) {WorkingCopyUses};");
            migrationBuilder.Sql(
                $"INSERT INTO [PostPhotoUses] ([SiteId], [PostId], [MediaAssetId], [Place]) {PublishedUses};");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing is lost that the code rolled back to keeps: the index is derived from the posts, and the code before it
            // reads no focal point's date.
            migrationBuilder.DropTable(
                name: "PostPhotoUses");

            migrationBuilder.DropColumn(
                name: "FocalMovedAt",
                table: "MediaAssets");
        }
    }
}
