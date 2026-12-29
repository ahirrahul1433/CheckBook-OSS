using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class V13SecurityTokenVersionAndIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TokenVersion",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql("DROP INDEX IF EXISTS \"IX_Users_CompanyId_UserName\";");

            migrationBuilder.Sql("CREATE INDEX IF NOT EXISTS \"IX_Users_CompanyId\" ON \"Users\" (\"CompanyId\");");

            migrationBuilder.CreateIndex(
                name: "IX_Users_UserName_Active",
                table: "Users",
                column: "UserName",
                unique: true,
                filter: "\"IsActive\" = true");

            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Users_UserName_Normalized_Active\" ON \"Users\" (LOWER(BTRIM(\"UserName\"))) WHERE \"IsActive\" = true;");

            // StockTransfers.xmin is configured as PostgreSQL system concurrency token (xid, IsRowVersion).
            // No DDL drop/alter is executed so production tables remain intact and zero data is altered.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS \"IX_Users_UserName_Normalized_Active\";");

            migrationBuilder.DropIndex(
                name: "IX_Users_UserName_Active",
                table: "Users");

            migrationBuilder.CreateIndex(
                name: "IX_Users_CompanyId_UserName",
                table: "Users",
                columns: new[] { "CompanyId", "UserName" },
                unique: true);

            migrationBuilder.DropColumn(
                name: "TokenVersion",
                table: "Users");
        }
    }
}
