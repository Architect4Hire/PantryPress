using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PantryPress.MigrationService.Migrations
{
    /// <inheritdoc />
    public partial class PostImages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FeaturedImageAlt",
                table: "Posts",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FeaturedImageId",
                table: "Posts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PinnableImageAlt",
                table: "Posts",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PinnableImageId",
                table: "Posts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_FeaturedImage",
                table: "Posts",
                sql: "([FeaturedImageId] IS NULL AND [FeaturedImageAlt] IS NULL) OR ([FeaturedImageId] IS NOT NULL AND [FeaturedImageId] <> '00000000-0000-0000-0000-000000000000' AND [FeaturedImageAlt] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_PinnableImage",
                table: "Posts",
                sql: "([PinnableImageId] IS NULL AND [PinnableImageAlt] IS NULL) OR ([PinnableImageId] IS NOT NULL AND [PinnableImageId] <> '00000000-0000-0000-0000-000000000000' AND [PinnableImageAlt] IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back would drop the featured and pinnable images bloggers chose, and the words they wrote for them, and
            // leave published revisions in snapshot format 3 - every publish since this migration, with an image or not -
            // that the build before it cannot read. Refuse while there are any, holding both tables so none is written
            // between the check and the drop (as the earlier migrations do).
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [Posts] WITH (TABLOCKX, HOLDLOCK) WHERE [FeaturedImageId] IS NOT NULL OR [PinnableImageId] IS NOT NULL)
                    THROW 51030, N'Posts has posts with a featured or pinnable image; rolling back the PostImages migration would lose them and their words.', 1;
                IF EXISTS (SELECT 1 FROM [PostRevisions] WITH (TABLOCKX, HOLDLOCK) WHERE [SnapshotVersion] = 3)
                    THROW 51031, N'PostRevisions has published revisions in snapshot format 3; rolling back the PostImages migration would leave history the build before it cannot read.', 1;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_Posts_FeaturedImage",
                table: "Posts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Posts_PinnableImage",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "FeaturedImageAlt",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "FeaturedImageId",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "PinnableImageAlt",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "PinnableImageId",
                table: "Posts");
        }
    }
}
