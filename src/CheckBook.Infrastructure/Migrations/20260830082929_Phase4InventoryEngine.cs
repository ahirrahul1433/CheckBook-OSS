using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Phase4InventoryEngine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "WarehouseId",
                table: "StockAdjustments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "StockTransferLineId",
                table: "InventoryLayers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WarehouseId",
                table: "InventoryLayers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "StockTransferLineId",
                table: "FIFOAllocations",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StockTransfers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    FinancialYearId = table.Column<int>(type: "integer", nullable: false),
                    TransferNo = table.Column<string>(type: "text", nullable: false),
                    TransferDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Remarks = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    TransferType = table.Column<string>(type: "text", nullable: false),
                    ReversalOfTransferId = table.Column<int>(type: "integer", nullable: true),
                    xmin = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockTransfers", x => x.Id);
                    table.UniqueConstraint("AK_StockTransfers_Id_CompanyId", x => new { x.Id, x.CompanyId });
                    table.CheckConstraint("CK_StockTransfer_Reversal", "(\"TransferType\" = 'Normal' AND \"ReversalOfTransferId\" IS NULL) OR (\"TransferType\" = 'Reversal' AND \"ReversalOfTransferId\" IS NOT NULL)");
                    table.CheckConstraint("CK_StockTransfer_SelfRef", "\"Id\" != \"ReversalOfTransferId\"");
                    table.ForeignKey(
                        name: "FK_StockTransfers_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_StockTransfers_FinancialYears_FinancialYearId_CompanyId",
                        columns: x => new { x.FinancialYearId, x.CompanyId },
                        principalTable: "FinancialYears",
                        principalColumns: new[] { "Id", "CompanyId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockTransfers_StockTransfers_ReversalOfTransferId_CompanyId",
                        columns: x => new { x.ReversalOfTransferId, x.CompanyId },
                        principalTable: "StockTransfers",
                        principalColumns: new[] { "Id", "CompanyId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Warehouses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    WarehouseCode = table.Column<string>(type: "text", nullable: false),
                    WarehouseName = table.Column<string>(type: "text", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Warehouses", x => x.Id);
                    table.UniqueConstraint("AK_Warehouses_Id_CompanyId", x => new { x.Id, x.CompanyId });
                    table.ForeignKey(
                        name: "FK_Warehouses_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "StockTransferLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    StockTransferId = table.Column<int>(type: "integer", nullable: false),
                    ProductId = table.Column<int>(type: "integer", nullable: false),
                    FromWarehouseId = table.Column<int>(type: "integer", nullable: false),
                    ToWarehouseId = table.Column<int>(type: "integer", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockTransferLines", x => x.Id);
                    table.UniqueConstraint("AK_StockTransferLines_Id_CompanyId", x => new { x.Id, x.CompanyId });
                    table.CheckConstraint("CK_StockTransferLine_Qty", "\"Quantity\" > 0");
                    table.CheckConstraint("CK_StockTransferLine_Wh", "\"FromWarehouseId\" != \"ToWarehouseId\"");
                    table.ForeignKey(
                        name: "FK_StockTransferLines_Products_ProductId_CompanyId",
                        columns: x => new { x.ProductId, x.CompanyId },
                        principalTable: "Products",
                        principalColumns: new[] { "Id", "CompanyId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockTransferLines_StockTransfers_StockTransferId_CompanyId",
                        columns: x => new { x.StockTransferId, x.CompanyId },
                        principalTable: "StockTransfers",
                        principalColumns: new[] { "Id", "CompanyId" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_StockTransferLines_Warehouses_FromWarehouseId_CompanyId",
                        columns: x => new { x.FromWarehouseId, x.CompanyId },
                        principalTable: "Warehouses",
                        principalColumns: new[] { "Id", "CompanyId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockTransferLines_Warehouses_ToWarehouseId_CompanyId",
                        columns: x => new { x.ToWarehouseId, x.CompanyId },
                        principalTable: "Warehouses",
                        principalColumns: new[] { "Id", "CompanyId" },
                        onDelete: ReferentialAction.Restrict);
                });




            migrationBuilder.Sql(@"
DO $$ 
DECLARE
    comp RECORD;
    main_wh_id INT;
BEGIN
    FOR comp IN SELECT ""Id"" FROM ""Companies"" LOOP
        INSERT INTO ""Warehouses"" (""CompanyId"", ""WarehouseCode"", ""WarehouseName"", ""IsActive"", ""CreatedAt"")
        VALUES (comp.""Id"", 'MAIN', 'Main Warehouse', true, NOW())
        RETURNING ""Id"" INTO main_wh_id;

        UPDATE ""InventoryLayers"" 
        SET ""WarehouseId"" = main_wh_id 
        WHERE ""CompanyId"" = comp.""Id"";

        UPDATE ""StockAdjustments"" 
        SET ""WarehouseId"" = main_wh_id 
        WHERE ""CompanyId"" = comp.""Id"";
    END LOOP;
END $$;");

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustments_WarehouseId",
                table: "StockAdjustments",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryLayers_StockTransferLineId_CompanyId",
                table: "InventoryLayers",
                columns: new[] { "StockTransferLineId", "CompanyId" });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryLayers_WarehouseId",
                table: "InventoryLayers",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_FIFOAllocations_StockTransferLineId_CompanyId",
                table: "FIFOAllocations",
                columns: new[] { "StockTransferLineId", "CompanyId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferLines_FromWarehouseId_CompanyId",
                table: "StockTransferLines",
                columns: new[] { "FromWarehouseId", "CompanyId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferLines_ProductId_CompanyId",
                table: "StockTransferLines",
                columns: new[] { "ProductId", "CompanyId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferLines_StockTransferId_CompanyId",
                table: "StockTransferLines",
                columns: new[] { "StockTransferId", "CompanyId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferLines_ToWarehouseId_CompanyId",
                table: "StockTransferLines",
                columns: new[] { "ToWarehouseId", "CompanyId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfers_CompanyId_ReversalOfTransferId",
                table: "StockTransfers",
                columns: new[] { "CompanyId", "ReversalOfTransferId" },
                unique: true,
                filter: "\"ReversalOfTransferId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfers_FinancialYearId_CompanyId",
                table: "StockTransfers",
                columns: new[] { "FinancialYearId", "CompanyId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfers_ReversalOfTransferId_CompanyId",
                table: "StockTransfers",
                columns: new[] { "ReversalOfTransferId", "CompanyId" });

            migrationBuilder.CreateIndex(
                name: "IX_Warehouses_CompanyId",
                table: "Warehouses",
                column: "CompanyId");

            migrationBuilder.AddForeignKey(
                name: "FK_FIFOAllocations_StockTransferLines_StockTransferLineId_Comp~",
                table: "FIFOAllocations",
                columns: new[] { "StockTransferLineId", "CompanyId" },
                principalTable: "StockTransferLines",
                principalColumns: new[] { "Id", "CompanyId" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_InventoryLayers_StockTransferLines_StockTransferLineId_Comp~",
                table: "InventoryLayers",
                columns: new[] { "StockTransferLineId", "CompanyId" },
                principalTable: "StockTransferLines",
                principalColumns: new[] { "Id", "CompanyId" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_InventoryLayers_Warehouses_WarehouseId",
                table: "InventoryLayers",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_StockAdjustments_Warehouses_WarehouseId",
                table: "StockAdjustments",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FIFOAllocations_StockTransferLines_StockTransferLineId_Comp~",
                table: "FIFOAllocations");

            migrationBuilder.DropForeignKey(
                name: "FK_InventoryLayers_StockTransferLines_StockTransferLineId_Comp~",
                table: "InventoryLayers");

            migrationBuilder.DropForeignKey(
                name: "FK_InventoryLayers_Warehouses_WarehouseId",
                table: "InventoryLayers");

            migrationBuilder.DropForeignKey(
                name: "FK_StockAdjustments_Warehouses_WarehouseId",
                table: "StockAdjustments");

            migrationBuilder.DropTable(
                name: "StockTransferLines");

            migrationBuilder.DropTable(
                name: "StockTransfers");

            migrationBuilder.DropTable(
                name: "Warehouses");

            migrationBuilder.DropIndex(
                name: "IX_StockAdjustments_WarehouseId",
                table: "StockAdjustments");

            migrationBuilder.DropIndex(
                name: "IX_InventoryLayers_StockTransferLineId_CompanyId",
                table: "InventoryLayers");

            migrationBuilder.DropIndex(
                name: "IX_InventoryLayers_WarehouseId",
                table: "InventoryLayers");

            migrationBuilder.DropIndex(
                name: "IX_FIFOAllocations_StockTransferLineId_CompanyId",
                table: "FIFOAllocations");

            migrationBuilder.DropColumn(
                name: "WarehouseId",
                table: "StockAdjustments");

            migrationBuilder.DropColumn(
                name: "StockTransferLineId",
                table: "InventoryLayers");

            migrationBuilder.DropColumn(
                name: "WarehouseId",
                table: "InventoryLayers");

            migrationBuilder.DropColumn(
                name: "StockTransferLineId",
                table: "FIFOAllocations");
        }
    }
}
