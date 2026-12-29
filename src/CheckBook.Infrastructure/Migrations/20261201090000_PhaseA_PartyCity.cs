using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PhaseA_PartyCity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "City",
                table: "Parties",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "City",
                table: "Parties");
        }
    }
}
