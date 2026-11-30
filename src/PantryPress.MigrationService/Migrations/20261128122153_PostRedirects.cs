using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PantryPress.MigrationService.Migrations
{
    /// <inheritdoc />
    public partial class PostRedirects : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "UpdatedOn",
                table: "Posts",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Redirects",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FromSlug = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                    PostId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Redirects", x => new { x.SiteId, x.Id });
                    table.CheckConstraint("CK_Redirects_FromSlug_Shape", "LEN([FromSlug]) BETWEEN 1 AND 100 AND [FromSlug] NOT LIKE '%[^a-z0-9-]%' COLLATE Latin1_General_100_BIN2 AND [FromSlug] NOT LIKE '-%' AND [FromSlug] NOT LIKE '%-' AND [FromSlug] NOT LIKE '%--%'");
                    table.ForeignKey(
                        name: "FK_Redirects_Posts_SiteId_PostId",
                        columns: x => new { x.SiteId, x.PostId },
                        principalTable: "Posts",
                        principalColumns: new[] { "SiteId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_UpdatedOn",
                table: "Posts",
                sql: "[UpdatedOn] IS NULL OR ([FirstPublishedAt] IS NOT NULL AND [UpdatedOn] >= [FirstPublishedAt])");

            migrationBuilder.CreateIndex(
                name: "IX_Redirects_FromSlug",
                table: "Redirects",
                columns: new[] { "SiteId", "FromSlug" });

            migrationBuilder.CreateIndex(
                name: "UX_Redirects_Post",
                table: "Redirects",
                columns: new[] { "SiteId", "PostId", "FromSlug" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back would erase every redirect a post's move left behind, sending its old readers to nothing, and
            // every post's "Updated on" date. Refuse while there are any, holding both tables so none is written between the
            // check and the drop (as the earlier migrations do).
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [Redirects] WITH (TABLOCKX, HOLDLOCK))
                    THROW 51024, N'Redirects has rows; rolling back the PostRedirects migration would erase every redirect a moved post left behind.', 1;
                IF EXISTS (SELECT 1 FROM [Posts] WITH (TABLOCKX, HOLDLOCK) WHERE [UpdatedOn] IS NOT NULL)
                    THROW 51025, N'Posts has updated-on dates; rolling back the PostRedirects migration would erase them.', 1;
                """);
            migrationBuilder.DropTable(
                name: "Redirects");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Posts_UpdatedOn",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "UpdatedOn",
                table: "Posts");
        }
    }
}
