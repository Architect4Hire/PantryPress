using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PantryPress.MigrationService.Migrations
{
    /// <inheritdoc />
    public partial class Posts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Posts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Slug = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Excerpt = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Body = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AuthorAccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SeoTitle = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    MetaDescription = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: true),
                    CanonicalUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ScheduledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FirstPublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Posts", x => new { x.SiteId, x.Id });
                    table.CheckConstraint("CK_Posts_Body", "ISJSON([Body]) = 1");
                    table.CheckConstraint("CK_Posts_CanonicalUrl", "[CanonicalUrl] IS NULL OR (LEN([CanonicalUrl]) > 8 AND LEFT([CanonicalUrl], 8) = 'https://' COLLATE Latin1_General_100_BIN2) OR (LEN([CanonicalUrl]) > 7 AND LEFT([CanonicalUrl], 7) = 'http://' COLLATE Latin1_General_100_BIN2)");
                    table.CheckConstraint("CK_Posts_FirstPublishedAt", "([Status] = 0 AND [FirstPublishedAt] IS NULL) OR ([Status] IN (2, 3) AND [FirstPublishedAt] IS NOT NULL) OR [Status] = 1");
                    table.CheckConstraint("CK_Posts_ScheduledAt", "([Status] = 1 AND [ScheduledAt] IS NOT NULL) OR ([Status] <> 1 AND [ScheduledAt] IS NULL)");
                    table.CheckConstraint("CK_Posts_Slug_Shape", "LEN([Slug]) BETWEEN 1 AND 100 AND [Slug] NOT LIKE '%[^a-z0-9-]%' COLLATE Latin1_General_100_BIN2 AND [Slug] NOT LIKE '-%' AND [Slug] NOT LIKE '%-' AND [Slug] NOT LIKE '%--%'");
                    table.CheckConstraint("CK_Posts_Status", "[Status] IN (0, 1, 2, 3)");
                    table.CheckConstraint("CK_Posts_Text", "([Excerpt] IS NULL OR LEN([Excerpt]) > 0) AND ([SeoTitle] IS NULL OR LEN([SeoTitle]) > 0) AND ([MetaDescription] IS NULL OR LEN([MetaDescription]) > 0)");
                    table.CheckConstraint("CK_Posts_Title", "LEN([Title]) > 0");
                    table.CheckConstraint("CK_Posts_UpdatedAt", "[UpdatedAt] >= [CreatedAt]");
                });

            migrationBuilder.CreateIndex(
                name: "UX_Posts_Slug",
                table: "Posts",
                columns: new[] { "SiteId", "Slug" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back would take every site's posts and every word of them. Refuse while there are any, holding the table
            // so none is added between the check and the drop (as the Recipes migration does).
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [Posts] WITH (TABLOCKX, HOLDLOCK))
                    THROW 51016, N'Posts has rows; rolling back the Posts migration would erase every post.', 1;
                """);
            migrationBuilder.DropTable(
                name: "Posts");
        }
    }
}
