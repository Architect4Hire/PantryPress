using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PantryPress.MigrationService.Migrations
{
    /// <inheritdoc />
    public partial class PostReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ReviewRequired",
                table: "Sites",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReviewChangedAt",
                table: "Posts",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewNote",
                table: "Posts",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReviewState",
                table: "Posts",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_Review",
                table: "Posts",
                sql: "(([ReviewState] = 0 AND [ReviewChangedAt] IS NULL) OR ([ReviewState] <> 0 AND [ReviewChangedAt] IS NOT NULL AND [Status] <> 1 AND [DeletedAt] IS NULL)) AND ([ReviewNote] IS NULL OR ([ReviewState] = 2 AND LEN([ReviewNote]) > 0))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_ReviewState",
                table: "Posts",
                sql: "[ReviewState] IN (0, 1, 2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back would drop who is waiting for review, the notes reviewers wrote, and an Owner's choice that
            // Authors' posts be reviewed - after which those Authors could publish again. Refuse while any of it is held,
            // holding both tables so none is written between the check and the drop (as the earlier migrations do).
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [Posts] WITH (TABLOCKX, HOLDLOCK) WHERE [ReviewState] <> 0)
                    THROW 51026, N'Posts has posts submitted for review or returned; rolling back the PostReview migration would lose them and their notes.', 1;
                IF EXISTS (SELECT 1 FROM [Sites] WITH (TABLOCKX, HOLDLOCK) WHERE [ReviewRequired] = 1)
                    THROW 51027, N'Sites has sites that ask for review; rolling back the PostReview migration would let their authors publish unreviewed.', 1;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_Posts_Review",
                table: "Posts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Posts_ReviewState",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "ReviewRequired",
                table: "Sites");

            migrationBuilder.DropColumn(
                name: "ReviewChangedAt",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "ReviewNote",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "ReviewState",
                table: "Posts");
        }
    }
}
