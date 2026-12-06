using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PantryPress.MigrationService.Migrations
{
    /// <inheritdoc />
    public partial class MediaEditVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The version of a blogger's own words for a photo (PP6.6, from review): zero for every photo already there, as
            // for a new one, and moved only by a change to its words or focal point - so the Worker's work on a photo never
            // tells a blogger someone else changed it. Rolling back loses nothing a later save needs: it drops the token alone.
            migrationBuilder.AddColumn<int>(
                name: "EditVersion",
                table: "MediaAssets",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "CK_MediaAssets_EditVersion",
                table: "MediaAssets",
                sql: "[EditVersion] >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_MediaAssets_EditVersion",
                table: "MediaAssets");

            migrationBuilder.DropColumn(
                name: "EditVersion",
                table: "MediaAssets");
        }
    }
}
