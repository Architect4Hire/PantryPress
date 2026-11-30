using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PantryPress.MigrationService.Migrations
{
    /// <inheritdoc />
    public partial class PostPublishing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Posts_DeletedAt",
                table: "Posts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Posts_FirstPublishedAt",
                table: "Posts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Posts_Status",
                table: "Posts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_DeletedAt",
                table: "Posts",
                sql: "[DeletedAt] IS NULL OR ([DeletedAt] >= [CreatedAt] AND [Status] IN (0, 3))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_FirstPublishedAt",
                table: "Posts",
                sql: "([Status] = 0 AND [FirstPublishedAt] IS NULL) OR ([Status] IN (4, 2, 3) AND [FirstPublishedAt] IS NOT NULL) OR [Status] = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_Status",
                table: "Posts",
                sql: "[Status] IN (0, 1, 2, 3, 4)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back would leave rows the narrower checks refuse - a post publishing, or one taken down and then
            // deleted - and published revisions in a snapshot format the build before this one cannot read. Refuse while
            // there are any, holding both tables so none is written between the check and the drop (as the earlier
            // migrations do).
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [Posts] WITH (TABLOCKX, HOLDLOCK) WHERE [Status] = 4 OR ([DeletedAt] IS NOT NULL AND [Status] = 3))
                    THROW 51022, N'Posts has publishing posts or deleted posts that were taken down; rolling back the PostPublishing migration would leave rows its checks refuse.', 1;
                IF EXISTS (SELECT 1 FROM [PostRevisions] WITH (TABLOCKX, HOLDLOCK) WHERE [SnapshotVersion] = 2)
                    THROW 51023, N'PostRevisions has published revisions in snapshot format 2; rolling back the PostPublishing migration would leave history the build before it cannot read.', 1;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_Posts_DeletedAt",
                table: "Posts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Posts_FirstPublishedAt",
                table: "Posts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Posts_Status",
                table: "Posts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_DeletedAt",
                table: "Posts",
                sql: "[DeletedAt] IS NULL OR ([DeletedAt] >= [CreatedAt] AND [Status] = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_FirstPublishedAt",
                table: "Posts",
                sql: "([Status] = 0 AND [FirstPublishedAt] IS NULL) OR ([Status] IN (2, 3) AND [FirstPublishedAt] IS NOT NULL) OR [Status] = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_Status",
                table: "Posts",
                sql: "[Status] IN (0, 1, 2, 3)");
        }
    }
}
