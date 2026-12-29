using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Sprint3B_BatchExpiry_DueDate_Timezone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BatchNo",
                table: "InventoryLayers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiryDate",
                table: "InventoryLayers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "MfgDate",
                table: "InventoryLayers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BatchNo",
                table: "InvoiceItems",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiryDate",
                table: "InvoiceItems",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "MfgDate",
                table: "InvoiceItems",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DueDate",
                table: "Invoices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CreditDays",
                table: "Parties",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Timezone",
                table: "Companies",
                type: "text",
                nullable: false,
                defaultValue: "Asia/Kolkata");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BatchNo",
                table: "InventoryLayers");

            migrationBuilder.DropColumn(
                name: "ExpiryDate",
                table: "InventoryLayers");

            migrationBuilder.DropColumn(
                name: "MfgDate",
                table: "InventoryLayers");

            migrationBuilder.DropColumn(
                name: "BatchNo",
                table: "InvoiceItems");

            migrationBuilder.DropColumn(
                name: "ExpiryDate",
                table: "InvoiceItems");

            migrationBuilder.DropColumn(
                name: "MfgDate",
                table: "InvoiceItems");

            migrationBuilder.DropColumn(
                name: "DueDate",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "CreditDays",
                table: "Parties");

            migrationBuilder.DropColumn(
                name: "Timezone",
                table: "Companies");
        }
    }
}
