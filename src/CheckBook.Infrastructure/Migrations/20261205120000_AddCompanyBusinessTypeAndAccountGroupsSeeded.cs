using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanyBusinessTypeAndAccountGroupsSeeded : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AccountGroupsSeeded",
                table: "Companies",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "BusinessType",
                table: "Companies",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "Proprietorship");

            // Backfill flag for existing companies whose account groups were already initialized
            // so deleted or deactivated groups are never re-seeded on subsequent GET calls.
            migrationBuilder.Sql("""
                UPDATE "Companies" c
                SET "AccountGroupsSeeded" = true
                WHERE EXISTS (
                    SELECT 1 FROM "AccountGroups" ag
                    WHERE ag."CompanyId" = c."Id"
                );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AccountGroupsSeeded",
                table: "Companies");

            migrationBuilder.DropColumn(
                name: "BusinessType",
                table: "Companies");
        }
    }
}
