using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PantryPress.MigrationService.Migrations
{
    /// <inheritdoc />
    public partial class MediaStorageQuota : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A site's storage (PP6.8): what an upload is measured against is the sum of its counted photos' sizes, read from
            // this index alone, led by the site. Adds nothing and changes no row, so rolling back loses nothing but speed.
            migrationBuilder.CreateIndex(
                name: "IX_MediaAssets_Storage",
                table: "MediaAssets",
                columns: new[] { "SiteId", "Status", "SizeBytes" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MediaAssets_Storage",
                table: "MediaAssets");
        }
    }
}
