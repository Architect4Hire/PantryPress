using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PantryPress.MigrationService.Migrations
{
    /// <inheritdoc />
    public partial class MediaLibrary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // What went wrong with a photo (PP6.6): nullable, so the photos already there - none refused outside a developer's
            // machine - have none, as a photo with nothing wrong has none. The library's list reads its own index, led by the
            // site (tenancy.md rule 1).
            migrationBuilder.AddColumn<int>(
                name: "Problem",
                table: "MediaAssets",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MediaAssets_List",
                table: "MediaAssets",
                columns: new[] { "SiteId", "CreatedAt", "Id" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_MediaAssets_Problem",
                table: "MediaAssets",
                sql: "[Problem] IS NULL OR ([Status] = 3 AND [Problem] IN (1, 2, 3, 4, 5, 6, 7, 8)) OR ([Status] = 2 AND [Problem] IN (9, 10))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back would forget why each refused photo was refused, and which ready ones could not be prepared, which
            // nothing could tell again. Refuse while any photo records one, holding the table so none is written between the
            // check and the drop (as the earlier migrations do).
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [MediaAssets] WITH (TABLOCKX, HOLDLOCK) WHERE [Problem] IS NOT NULL)
                    THROW 51033, N'MediaAssets has photos that record what went wrong with them; rolling back the MediaLibrary migration would lose it.', 1;
                """);
            migrationBuilder.DropIndex(
                name: "IX_MediaAssets_List",
                table: "MediaAssets");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MediaAssets_Problem",
                table: "MediaAssets");

            migrationBuilder.DropColumn(
                name: "Problem",
                table: "MediaAssets");
        }
    }
}
