using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PantryPress.MigrationService.Migrations
{
    /// <inheritdoc />
    public partial class PostRevisions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PostRevisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SiteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PostId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    SnapshotVersion = table.Column<int>(type: "int", nullable: false),
                    Snapshot = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ContentHash = table.Column<byte[]>(type: "binary(32)", fixedLength: true, maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostRevisions", x => new { x.SiteId, x.Id });
                    table.CheckConstraint("CK_PostRevisions_Kind", "[Kind] IN (1, 2)");
                    table.CheckConstraint("CK_PostRevisions_Number", "[Number] >= 1");
                    table.CheckConstraint("CK_PostRevisions_Snapshot", "ISJSON([Snapshot]) = 1");
                    table.CheckConstraint("CK_PostRevisions_SnapshotVersion", "[SnapshotVersion] >= 1");
                    table.ForeignKey(
                        name: "FK_PostRevisions_Posts_SiteId_PostId",
                        columns: x => new { x.SiteId, x.PostId },
                        principalTable: "Posts",
                        principalColumns: new[] { "SiteId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PostRevisions_Kind",
                table: "PostRevisions",
                columns: new[] { "SiteId", "PostId", "Kind", "Number" });

            migrationBuilder.CreateIndex(
                name: "UX_PostRevisions_Number",
                table: "PostRevisions",
                columns: new[] { "SiteId", "PostId", "Number" },
                unique: true);

            // A revision is written once and never changed or removed (POST-003: history is never rewritten). The context
            // refuses a change, a removal, and a bulk write before any of them is sent; this refuses everything that never
            // passes through the context, raw SQL included. THROW inside a trigger rolls back the whole transaction.
            // Erasing a site or an account (ADR 0003, PP19.11a) changes this deliberately, in a migration of its own.
            migrationBuilder.Sql(
                """
                CREATE TRIGGER [TR_PostRevisions_Immutable] ON [PostRevisions]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51017, N'A post revision is never changed or removed once written.', 1;
                END
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // DROP TABLE fires no delete trigger, so rolling back would erase every version a blogger could restore, and
            // what a reader was shown once PP5.14 writes published revisions here (PP-D04). Refuse while there is any,
            // holding the table so none is added between the check and the drop. Dropping the table drops its trigger with
            // it.
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [PostRevisions] WITH (TABLOCKX, HOLDLOCK))
                    THROW 51018, N'PostRevisions has rows; rolling back the PostRevisions migration would erase every post revision.', 1;
                """);
            migrationBuilder.DropTable(
                name: "PostRevisions");
        }
    }
}
