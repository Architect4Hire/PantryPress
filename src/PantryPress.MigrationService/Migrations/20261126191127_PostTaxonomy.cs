using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PantryPress.MigrationService.Migrations
{
    /// <inheritdoc />
    public partial class PostTaxonomy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PostTerms",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false, collation: "Latin1_General_100_CI_AI"),
                    Slug = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostTerms", x => new { x.SiteId, x.Id });
                    table.CheckConstraint("CK_PostTerms_Description", "[Description] IS NULL OR LEN([Description]) > 0");
                    table.CheckConstraint("CK_PostTerms_Kind", "[Kind] IN (1, 2)");
                    table.CheckConstraint("CK_PostTerms_Name", "LEN([Name]) > 0");
                    table.CheckConstraint("CK_PostTerms_Slug_Shape", "LEN([Slug]) BETWEEN 1 AND 100 AND [Slug] NOT LIKE '%[^a-z0-9-]%' COLLATE Latin1_General_100_BIN2 AND [Slug] NOT LIKE '-%' AND [Slug] NOT LIKE '%-' AND [Slug] NOT LIKE '%--%'");
                    table.CheckConstraint("CK_PostTerms_UpdatedAt", "[UpdatedAt] >= [CreatedAt]");
                });

            migrationBuilder.CreateTable(
                name: "PostTermLinks",
                columns: table => new
                {
                    SiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PostId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PostTermId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostTermLinks", x => new { x.SiteId, x.PostId, x.PostTermId });
                    table.CheckConstraint("CK_PostTermLinks_Position", "[Position] >= 0");
                    table.ForeignKey(
                        name: "FK_PostTermLinks_PostTerms_SiteId_PostTermId",
                        columns: x => new { x.SiteId, x.PostTermId },
                        principalTable: "PostTerms",
                        principalColumns: new[] { "SiteId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PostTermLinks_Posts_SiteId_PostId",
                        columns: x => new { x.SiteId, x.PostId },
                        principalTable: "Posts",
                        principalColumns: new[] { "SiteId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PostTermLinks_Term",
                table: "PostTermLinks",
                columns: new[] { "SiteId", "PostTermId" });

            migrationBuilder.CreateIndex(
                name: "IX_PostTerms_Kind_Name",
                table: "PostTerms",
                columns: new[] { "SiteId", "Kind", "Name" });

            migrationBuilder.CreateIndex(
                name: "UX_PostTerms_Slug",
                table: "PostTerms",
                columns: new[] { "SiteId", "Kind", "Slug" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back would take every site's categories and tags, and how every post was filed under them. Refuse
            // while there are any, holding each table so no row is added between the check and the drop (as the Posts and
            // PostRevisions migrations do). The links are checked first, because dropping their table is what would lose
            // the filing even where the words themselves were empty.
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [PostTermLinks] WITH (TABLOCKX, HOLDLOCK))
                    THROW 51019, N'PostTermLinks has rows; rolling back the PostTaxonomy migration would erase how every post is filed.', 1;
                IF EXISTS (SELECT 1 FROM [PostTerms] WITH (TABLOCKX, HOLDLOCK))
                    THROW 51020, N'PostTerms has rows; rolling back the PostTaxonomy migration would erase every category and tag.', 1;
                """);
            migrationBuilder.DropTable(
                name: "PostTermLinks");

            migrationBuilder.DropTable(
                name: "PostTerms");
        }
    }
}
