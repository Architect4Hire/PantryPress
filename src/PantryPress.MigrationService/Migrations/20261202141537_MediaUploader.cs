using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PantryPress.MigrationService.Migrations
{
    /// <inheritdoc />
    public partial class MediaUploader : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Who uploaded a photo (PP6.2): nullable, so the photos already there - none outside a developer's machine - have
            // none, as one the publishing API or an import makes will, and erasing the account clears it (PP19.11a).
            migrationBuilder.AddColumn<Guid>(
                name: "CreatedByAccountId",
                table: "MediaAssets",
                type: "uniqueidentifier",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back would forget who uploaded each photo, which nothing could tell again, so an Author could never be
            // limited to their own (SITE-010). Refuse while any photo records one, holding the table so none is written
            // between the check and the drop (as the earlier migrations do).
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [MediaAssets] WITH (TABLOCKX, HOLDLOCK) WHERE [CreatedByAccountId] IS NOT NULL)
                    THROW 51032, N'MediaAssets has photos that record who uploaded them; rolling back the MediaUploader migration would lose it.', 1;
                """);
            migrationBuilder.DropColumn(
                name: "CreatedByAccountId",
                table: "MediaAssets");
        }
    }
}
