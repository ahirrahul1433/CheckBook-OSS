using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Phase9StatutoryP0AndMigration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CessPercent",
                table: "Products",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "AckNo",
                table: "Invoices",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AckDate",
                table: "Invoices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CessAmount",
                table: "Invoices",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "EInvoiceStatus",
                table: "Invoices",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImsAction",
                table: "Invoices",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Irn",
                table: "Invoices",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsExportLut",
                table: "Invoices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsReverseCharge",
                table: "Invoices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "LutNumber",
                table: "Invoices",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SignedQrCode",
                table: "Invoices",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CessAmount",
                table: "InvoiceItems",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "CessPercent",
                table: "InvoiceItems",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "CessPercent", table: "Products");
            migrationBuilder.DropColumn(name: "AckNo", table: "Invoices");
            migrationBuilder.DropColumn(name: "AckDate", table: "Invoices");
            migrationBuilder.DropColumn(name: "CessAmount", table: "Invoices");
            migrationBuilder.DropColumn(name: "EInvoiceStatus", table: "Invoices");
            migrationBuilder.DropColumn(name: "ImsAction", table: "Invoices");
            migrationBuilder.DropColumn(name: "Irn", table: "Invoices");
            migrationBuilder.DropColumn(name: "IsExportLut", table: "Invoices");
            migrationBuilder.DropColumn(name: "IsReverseCharge", table: "Invoices");
            migrationBuilder.DropColumn(name: "LutNumber", table: "Invoices");
            migrationBuilder.DropColumn(name: "SignedQrCode", table: "Invoices");
            migrationBuilder.DropColumn(name: "CessAmount", table: "InvoiceItems");
            migrationBuilder.DropColumn(name: "CessPercent", table: "InvoiceItems");
        }
    }
}
