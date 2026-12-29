using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ScopeJournalInstrumentNoByVoucherType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Journals_CompanyId_InstrumentNo",
                table: "Journals");

            migrationBuilder.CreateIndex(
                name: "IX_Journals_CompanyId_VoucherType_InstrumentNo",
                table: "Journals",
                columns: new[] { "CompanyId", "VoucherType", "InstrumentNo" },
                unique: true,
                filter: "\"InstrumentNo\" IS NOT NULL AND \"Status\" != 2");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Journals_CompanyId_VoucherType_InstrumentNo",
                table: "Journals");

            migrationBuilder.CreateIndex(
                name: "IX_Journals_CompanyId_InstrumentNo",
                table: "Journals",
                columns: new[] { "CompanyId", "InstrumentNo" },
                unique: true,
                filter: "\"InstrumentNo\" IS NOT NULL AND \"Status\" != 2");
        }
    }
}
