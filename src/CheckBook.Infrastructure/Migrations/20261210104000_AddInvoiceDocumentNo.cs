using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddInvoiceDocumentNo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DocumentNo",
                table: "Invoices",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Invoice_CompanyPartyDocumentNo",
                table: "Invoices",
                columns: new[] { "CompanyId", "PartyId", "DocumentNo" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Invoice_CompanyPartyDocumentNo",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "DocumentNo",
                table: "Invoices");
        }
    }
}
