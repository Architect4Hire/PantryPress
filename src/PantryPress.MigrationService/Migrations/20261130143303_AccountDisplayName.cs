using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PantryPress.MigrationService.Migrations
{
    /// <inheritdoc />
    public partial class AccountDisplayName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DisplayName",
                table: "AspNetUsers",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_AspNetUsers_DisplayName",
                table: "AspNetUsers",
                sql: "[DisplayName] IS NULL OR LEN([DisplayName]) > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back would drop the names people gave themselves, which nothing else holds. Refuse while any is set,
            // holding the table so none is written between the check and the drop (as the earlier migrations do).
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [AspNetUsers] WITH (TABLOCKX, HOLDLOCK) WHERE [DisplayName] IS NOT NULL)
                    THROW 51028, N'AspNetUsers has accounts with a display name; rolling back the AccountDisplayName migration would lose them.', 1;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "CK_AspNetUsers_DisplayName",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "DisplayName",
                table: "AspNetUsers");
        }
    }
}
