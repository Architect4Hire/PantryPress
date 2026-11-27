using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PantryPress.MigrationService.Migrations
{
    /// <inheritdoc />
    public partial class PostDeletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_Posts_Slug",
                table: "Posts");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeletedAt",
                table: "Posts",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Posts_List",
                table: "Posts",
                columns: new[] { "SiteId", "UpdatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "UX_Posts_Slug",
                table: "Posts",
                columns: new[] { "SiteId", "Slug" },
                unique: true,
                filter: "[DeletedAt] IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_DeletedAt",
                table: "Posts",
                sql: "[DeletedAt] IS NULL OR ([DeletedAt] >= [CreatedAt] AND [Status] = 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back would bring every deleted post back to the blogger who threw it away, and the unfiltered unique
            // index it puts back cannot even be built where a deleted post and a live one share a web address. Refuse while
            // there are any, holding the table so none is deleted between the check and the drop (as the Posts,
            // PostRevisions, and PostTaxonomy migrations do).
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [Posts] WITH (TABLOCKX, HOLDLOCK) WHERE [DeletedAt] IS NOT NULL)
                    THROW 51021, N'Posts has deleted rows; rolling back the PostDeletion migration would bring every deleted post back.', 1;
                """);
            migrationBuilder.DropIndex(
                name: "IX_Posts_List",
                table: "Posts");

            migrationBuilder.DropIndex(
                name: "UX_Posts_Slug",
                table: "Posts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Posts_DeletedAt",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "Posts");

            migrationBuilder.CreateIndex(
                name: "UX_Posts_Slug",
                table: "Posts",
                columns: new[] { "SiteId", "Slug" },
                unique: true);
        }
    }
}
