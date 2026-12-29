using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class V141WarehouseCompositeFkAndPosShiftIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // F04 preflight integrity guard: fail loudly before adding composite FKs
            // if any historical row references a warehouse across tenants or has null CompanyId.
            migrationBuilder.Sql(@"
                DO $$
                DECLARE
                    v_bad_trade_orders bigint;
                    v_bad_recurring bigint;
                BEGIN
                    SELECT COUNT(*) INTO v_bad_trade_orders
                    FROM ""TradeOrders"" t
                    WHERE t.""WarehouseId"" IS NOT NULL
                      AND (
                          t.""CompanyId"" IS NULL
                          OR NOT EXISTS (
                              SELECT 1 FROM ""Warehouses"" w
                              WHERE w.""Id"" = t.""WarehouseId"" AND w.""CompanyId"" = t.""CompanyId""
                          )
                      );

                    IF v_bad_trade_orders > 0 THEN
                        RAISE EXCEPTION 'Migration preflight failed: % TradeOrders row(s) have a null CompanyId or cross-tenant WarehouseId.', v_bad_trade_orders;
                    END IF;

                    SELECT COUNT(*) INTO v_bad_recurring
                    FROM ""RecurringInvoices"" r
                    WHERE r.""WarehouseId"" IS NOT NULL
                      AND (
                          r.""CompanyId"" IS NULL
                          OR NOT EXISTS (
                              SELECT 1 FROM ""Warehouses"" w
                              WHERE w.""Id"" = r.""WarehouseId"" AND w.""CompanyId"" = r.""CompanyId""
                          )
                      );

                    IF v_bad_recurring > 0 THEN
                        RAISE EXCEPTION 'Migration preflight failed: % RecurringInvoices row(s) have a null CompanyId or cross-tenant WarehouseId.', v_bad_recurring;
                    END IF;
                END $$;
            ");

            migrationBuilder.DropForeignKey(
                name: "FK_RecurringInvoices_Warehouses_WarehouseId",
                table: "RecurringInvoices");

            migrationBuilder.DropForeignKey(
                name: "FK_TradeOrders_Warehouses_WarehouseId",
                table: "TradeOrders");

            migrationBuilder.DropIndex(
                name: "IX_TradeOrders_WarehouseId",
                table: "TradeOrders");

            migrationBuilder.DropIndex(
                name: "IX_RecurringInvoices_WarehouseId",
                table: "RecurringInvoices");

            migrationBuilder.CreateIndex(
                name: "IX_TradeOrders_WarehouseId_CompanyId",
                table: "TradeOrders",
                columns: new[] { "WarehouseId", "CompanyId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecurringInvoices_WarehouseId_CompanyId",
                table: "RecurringInvoices",
                columns: new[] { "WarehouseId", "CompanyId" });

            migrationBuilder.CreateIndex(
                name: "IX_PosShifts_CompanyId_OpenUnique",
                table: "PosShifts",
                column: "CompanyId",
                unique: true,
                filter: "\"Status\" = 'Open'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TradeOrders_WarehouseCompany",
                table: "TradeOrders",
                sql: "(\"WarehouseId\" IS NULL OR \"CompanyId\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RecurringInvoices_WarehouseCompany",
                table: "RecurringInvoices",
                sql: "(\"WarehouseId\" IS NULL OR \"CompanyId\" IS NOT NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_RecurringInvoices_Warehouses_WarehouseId_CompanyId",
                table: "RecurringInvoices",
                columns: new[] { "WarehouseId", "CompanyId" },
                principalTable: "Warehouses",
                principalColumns: new[] { "Id", "CompanyId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TradeOrders_Warehouses_WarehouseId_CompanyId",
                table: "TradeOrders",
                columns: new[] { "WarehouseId", "CompanyId" },
                principalTable: "Warehouses",
                principalColumns: new[] { "Id", "CompanyId" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RecurringInvoices_Warehouses_WarehouseId_CompanyId",
                table: "RecurringInvoices");

            migrationBuilder.DropForeignKey(
                name: "FK_TradeOrders_Warehouses_WarehouseId_CompanyId",
                table: "TradeOrders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TradeOrders_WarehouseCompany",
                table: "TradeOrders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RecurringInvoices_WarehouseCompany",
                table: "RecurringInvoices");

            migrationBuilder.DropIndex(
                name: "IX_TradeOrders_WarehouseId_CompanyId",
                table: "TradeOrders");

            migrationBuilder.DropIndex(
                name: "IX_RecurringInvoices_WarehouseId_CompanyId",
                table: "RecurringInvoices");

            migrationBuilder.DropIndex(
                name: "IX_PosShifts_CompanyId_OpenUnique",
                table: "PosShifts");

            migrationBuilder.CreateIndex(
                name: "IX_TradeOrders_WarehouseId",
                table: "TradeOrders",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringInvoices_WarehouseId",
                table: "RecurringInvoices",
                column: "WarehouseId");

            migrationBuilder.AddForeignKey(
                name: "FK_RecurringInvoices_Warehouses_WarehouseId",
                table: "RecurringInvoices",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TradeOrders_Warehouses_WarehouseId",
                table: "TradeOrders",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
