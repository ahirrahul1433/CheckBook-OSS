using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Sprint2_Constraints_Fix : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_InventoryLayer_Source",
                table: "InventoryLayers");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InventoryLayer_Source",
                table: "InventoryLayers",
                sql: "(\"InvoiceItemId\" IS NOT NULL AND \"StockAdjustmentLineId\" IS NULL AND \"StockTransferLineId\" IS NULL) OR (\"InvoiceItemId\" IS NULL AND \"StockAdjustmentLineId\" IS NOT NULL AND \"StockTransferLineId\" IS NULL) OR (\"InvoiceItemId\" IS NULL AND \"StockAdjustmentLineId\" IS NULL AND \"StockTransferLineId\" IS NOT NULL)");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FIFOAllocation_Source",
                table: "FIFOAllocations");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FIFOAllocation_Source",
                table: "FIFOAllocations",
                sql: "(\"SaleInvoiceItemId\" IS NOT NULL AND \"StockAdjustmentLineId\" IS NULL AND \"StockTransferLineId\" IS NULL) OR (\"SaleInvoiceItemId\" IS NULL AND \"StockAdjustmentLineId\" IS NOT NULL AND \"StockTransferLineId\" IS NULL) OR (\"SaleInvoiceItemId\" IS NULL AND \"StockAdjustmentLineId\" IS NULL AND \"StockTransferLineId\" IS NOT NULL)");

            migrationBuilder.DropIndex(
                name: "IX_Invoice_DuplicatePurchase",
                table: "Invoices");

            migrationBuilder.CreateIndex(
                name: "IX_Invoice_DuplicatePurchase",
                table: "Invoices",
                columns: new[] { "CompanyId", "PartyId", "InvoiceNo" },
                unique: true,
                filter: "\"InvoiceType\" = 'Purchase' AND \"IsCancelled\" = false");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_InventoryLayer_Source",
                table: "InventoryLayers");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InventoryLayer_Source",
                table: "InventoryLayers",
                sql: "(\"InvoiceItemId\" IS NOT NULL AND \"StockAdjustmentLineId\" IS NULL) OR (\"InvoiceItemId\" IS NULL AND \"StockAdjustmentLineId\" IS NOT NULL)");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FIFOAllocation_Source",
                table: "FIFOAllocations");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FIFOAllocation_Source",
                table: "FIFOAllocations",
                sql: "(\"SaleInvoiceItemId\" IS NOT NULL AND \"StockAdjustmentLineId\" IS NULL) OR (\"SaleInvoiceItemId\" IS NULL AND \"StockAdjustmentLineId\" IS NOT NULL)");

            migrationBuilder.DropIndex(
                name: "IX_Invoice_DuplicatePurchase",
                table: "Invoices");

            migrationBuilder.CreateIndex(
                name: "IX_Invoice_DuplicatePurchase",
                table: "Invoices",
                columns: new[] { "CompanyId", "PartyId", "InvoiceNo" },
                unique: true,
                filter: "\"InvoiceType\" = 'Purchase'");
        }
    }
}
