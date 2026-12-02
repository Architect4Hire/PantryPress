using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PantryPress.MigrationService.Migrations
{
    /// <inheritdoc />
    public partial class MediaAssets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MediaAssets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Type = table.Column<int>(type: "int", nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    ContentHash = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false),
                    OriginalBlob = table.Column<string>(type: "nvarchar(73)", maxLength: 73, nullable: true, collation: "Latin1_General_100_BIN2"),
                    Width = table.Column<int>(type: "int", nullable: true),
                    Height = table.Column<int>(type: "int", nullable: true),
                    AltText = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Caption = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Credit = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    FocalX = table.Column<short>(type: "smallint", nullable: false),
                    FocalY = table.Column<short>(type: "smallint", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MediaAssets", x => new { x.SiteId, x.Id });
                    table.CheckConstraint("CK_MediaAssets_ContentHash", "DATALENGTH([ContentHash]) = 32");
                    table.CheckConstraint("CK_MediaAssets_Dimensions", "([Status] = 2 AND [Width] IS NOT NULL AND [Width] >= 1 AND [Height] IS NOT NULL AND [Height] >= 1) OR ([Status] <> 2 AND [Width] IS NULL AND [Height] IS NULL)");
                    table.CheckConstraint("CK_MediaAssets_FileName", "LEN([FileName]) > 0 AND [FileName] NOT LIKE '%[/\\]%' COLLATE Latin1_General_100_BIN2");
                    table.CheckConstraint("CK_MediaAssets_FocalPoint", "[FocalX] BETWEEN 0 AND 1000 AND [FocalY] BETWEEN 0 AND 1000");
                    table.CheckConstraint("CK_MediaAssets_OriginalBlob", "[OriginalBlob] IS NULL OR [OriginalBlob] = LOWER(CONVERT(nvarchar(36), [SiteId])) + N'/' + LOWER(CONVERT(nvarchar(36), [Id])) COLLATE Latin1_General_100_BIN2");
                    table.CheckConstraint("CK_MediaAssets_OriginalKept", "([Status] IN (1, 2) AND [OriginalBlob] IS NOT NULL) OR ([Status] IN (0, 3) AND [OriginalBlob] IS NULL)");
                    table.CheckConstraint("CK_MediaAssets_SizeBytes", "[SizeBytes] >= 1");
                    table.CheckConstraint("CK_MediaAssets_Status", "[Status] IN (0, 1, 2, 3)");
                    table.CheckConstraint("CK_MediaAssets_Text", "([AltText] IS NULL OR LEN([AltText]) > 0) AND ([Caption] IS NULL OR LEN([Caption]) > 0) AND ([Credit] IS NULL OR LEN([Credit]) > 0)");
                    table.CheckConstraint("CK_MediaAssets_Type", "[Type] IN (1, 2, 3, 4)");
                    table.CheckConstraint("CK_MediaAssets_UpdatedAt", "[UpdatedAt] >= [CreatedAt]");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back would erase every photo's record - its words, and where its original is kept, which nothing can
            // rebuild. Refuse while there are any, holding the table so none is written between the check and the drop (as the
            // earlier migrations do).
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [MediaAssets] WITH (TABLOCKX, HOLDLOCK))
                    THROW 51029, N'MediaAssets has rows; rolling back the MediaAssets migration would erase every photo''s record and where its original is kept.', 1;
                """);
            migrationBuilder.DropTable(
                name: "MediaAssets");
        }
    }
}
