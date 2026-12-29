using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanyPrintTemplate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PrintTemplateJson",
                table: "Companies",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PrintTemplateJson",
                table: "Companies");
        }
    }
}
