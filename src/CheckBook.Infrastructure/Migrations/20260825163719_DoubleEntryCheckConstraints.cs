using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DoubleEntryCheckConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "CK_JournalLine_Amounts",
                table: "JournalLines",
                sql: "\"Debit\" >= 0 AND \"Credit\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_JournalLine_SingleSided",
                table: "JournalLines",
                sql: "\"Debit\" = 0 OR \"Credit\" = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_JournalLine_Amounts",
                table: "JournalLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_JournalLine_SingleSided",
                table: "JournalLines");
        }
    }
}
