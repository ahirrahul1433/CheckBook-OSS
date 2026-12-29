using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Phase5OrderCycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TradeOrders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    FinancialYearId = table.Column<int>(type: "integer", nullable: false),
                    OrderType = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false, defaultValue: "Quotation"),
                    OrderNo = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false, defaultValue: ""),
                    OrderDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ValidUntilDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    PartyId = table.Column<int>(type: "integer", nullable: false),
                    WarehouseId = table.Column<int>(type: "integer", nullable: true),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false, defaultValue: "Draft"),
                    GrossAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false, defaultValue: 0m),
                    DiscountAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false, defaultValue: 0m),
                    TaxAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false, defaultValue: 0m),
                    NetAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false, defaultValue: 0m),
                    Notes = table.Column<string>(type: "text", nullable: false, defaultValue: ""),
                    ConvertedInvoiceId = table.Column<int>(type: "integer", nullable: true),
                    IsCancelled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TradeOrders", x => x.Id);
                    table.UniqueConstraint("AK_TradeOrders_Id_CompanyId", x => new { x.Id, x.CompanyId });
                    table.ForeignKey(
                        name: "FK_TradeOrders_Companies_CompanyId",
                        column: x => x.CompanyId,
                        principalTable: "Companies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TradeOrders_FinancialYears_FinancialYearId_CompanyId",
                        columns: x => new { x.FinancialYearId, x.CompanyId },
                        principalTable: "FinancialYears",
                        principalColumns: new[] { "Id", "CompanyId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TradeOrders_Invoices_ConvertedInvoiceId_CompanyId",
                        columns: x => new { x.ConvertedInvoiceId, x.CompanyId },
                        principalTable: "Invoices",
                        principalColumns: new[] { "Id", "CompanyId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TradeOrders_Parties_PartyId_CompanyId",
                        columns: x => new { x.PartyId, x.CompanyId },
                        principalTable: "Parties",
                        principalColumns: new[] { "Id", "CompanyId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TradeOrders_Warehouses_WarehouseId",
                        column: x => x.WarehouseId,
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TradeOrderItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: false),
                    TradeOrderId = table.Column<int>(type: "integer", nullable: false),
                    ProductId = table.Column<int>(type: "integer", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,2)", nullable: false, defaultValue: 0m),
                    FreeQuantity = table.Column<decimal>(type: "decimal(18,2)", nullable: false, defaultValue: 0m),
                    Rate = table.Column<decimal>(type: "decimal(18,2)", nullable: false, defaultValue: 0m),
                    Discount = table.Column<decimal>(type: "decimal(18,2)", nullable: false, defaultValue: 0m),
                    GSTPercent = table.Column<decimal>(type: "decimal(18,2)", nullable: false, defaultValue: 0m),
                    TaxAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false, defaultValue: 0m),
                    LineTotal = table.Column<decimal>(type: "decimal(18,2)", nullable: false, defaultValue: 0m)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TradeOrderItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TradeOrderItems_Products_ProductId_CompanyId",
                        columns: x => new { x.ProductId, x.CompanyId },
                        principalTable: "Products",
                        principalColumns: new[] { "Id", "CompanyId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TradeOrderItems_TradeOrders_TradeOrderId_CompanyId",
                        columns: x => new { x.TradeOrderId, x.CompanyId },
                        principalTable: "TradeOrders",
                        principalColumns: new[] { "Id", "CompanyId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TradeOrders_CompanyId_OrderNo",
                table: "TradeOrders",
                columns: new[] { "CompanyId", "OrderNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TradeOrders_ConvertedInvoiceId_CompanyId",
                table: "TradeOrders",
                columns: new[] { "ConvertedInvoiceId", "CompanyId" });

            migrationBuilder.CreateIndex(
                name: "IX_TradeOrders_FinancialYearId_CompanyId",
                table: "TradeOrders",
                columns: new[] { "FinancialYearId", "CompanyId" });

            migrationBuilder.CreateIndex(
                name: "IX_TradeOrders_PartyId_CompanyId",
                table: "TradeOrders",
                columns: new[] { "PartyId", "CompanyId" });

            migrationBuilder.CreateIndex(
                name: "IX_TradeOrders_WarehouseId",
                table: "TradeOrders",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_TradeOrderItems_ProductId_CompanyId",
                table: "TradeOrderItems",
                columns: new[] { "ProductId", "CompanyId" });

            migrationBuilder.CreateIndex(
                name: "IX_TradeOrderItems_TradeOrderId_CompanyId",
                table: "TradeOrderItems",
                columns: new[] { "TradeOrderId", "CompanyId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TradeOrderItems");

            migrationBuilder.DropTable(
                name: "TradeOrders");
        }
    }
}
