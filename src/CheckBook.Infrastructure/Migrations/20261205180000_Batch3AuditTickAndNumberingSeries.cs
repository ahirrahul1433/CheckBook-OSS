using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Batch3AuditTickAndNumberingSeries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Invoice audit tick tracking
            migrationBuilder.AddColumn<DateTime>(
                name: "AuditedAt",
                table: "Invoices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AuditedBy",
                table: "Invoices",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsAudited",
                table: "Invoices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "LastAuditUnlockReason",
                table: "Invoices",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RequiresReAudit",
                table: "Invoices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // 2. Journal audit tick tracking
            migrationBuilder.AddColumn<DateTime>(
                name: "AuditedAt",
                table: "Journals",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AuditedBy",
                table: "Journals",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsAudited",
                table: "Journals",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "LastAuditUnlockReason",
                table: "Journals",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RequiresReAudit",
                table: "Journals",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // 3. DocumentSequence customizable numbering series fields
            migrationBuilder.AddColumn<bool>(
                name: "IncludeFinancialYear",
                table: "DocumentSequences",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "PaddingLength",
                table: "DocumentSequences",
                type: "integer",
                nullable: false,
                defaultValue: 4);

            migrationBuilder.AddColumn<string>(
                name: "Prefix",
                table: "DocumentSequences",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Separator",
                table: "DocumentSequences",
                type: "character varying(5)",
                maxLength: 5,
                nullable: false,
                defaultValue: "/");

            migrationBuilder.AddColumn<long>(
                name: "StartingNumber",
                table: "DocumentSequences",
                type: "bigint",
                nullable: false,
                defaultValue: 1L);

            // 4. Filtered unique indexes (safe for soft-deleted / cancelled / draft rows)
            migrationBuilder.CreateIndex(
                name: "IX_Invoice_Company_Fy_Type_InvoiceNo",
                table: "Invoices",
                columns: new[] { "CompanyId", "FinancialYearId", "InvoiceType", "InvoiceNo" },
                unique: true,
                filter: "\"IsCancelled\" = false AND \"InvoiceNo\" <> ''");

            migrationBuilder.CreateIndex(
                name: "IX_Journal_Company_Fy_VoucherNo",
                table: "Journals",
                columns: new[] { "CompanyId", "FinancialYearId", "VoucherType", "VoucherNo" },
                unique: true,
                filter: "\"Status\" = 1 AND \"IsReversal\" = false AND \"IsOpening\" = false AND \"VoucherNo\" <> '' AND \"VoucherNo\" <> 'DRAFT'");

            migrationBuilder.CreateIndex(
                name: "IX_Product_Company_ProductCode",
                table: "Products",
                columns: new[] { "CompanyId", "ProductCode" },
                unique: true,
                filter: "\"IsActive\" = true AND \"ProductCode\" <> ''");

            migrationBuilder.CreateIndex(
                name: "IX_Account_Company_AccountCode",
                table: "Accounts",
                columns: new[] { "CompanyId", "AccountCode" },
                unique: true,
                filter: "\"IsActive\" = true AND \"AccountCode\" <> ''");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_Invoice_Company_Fy_Type_InvoiceNo", table: "Invoices");
            migrationBuilder.DropIndex(name: "IX_Journal_Company_Fy_VoucherNo", table: "Journals");
            migrationBuilder.DropIndex(name: "IX_Product_Company_ProductCode", table: "Products");
            migrationBuilder.DropIndex(name: "IX_Account_Company_AccountCode", table: "Accounts");

            migrationBuilder.DropColumn(name: "AuditedAt", table: "Invoices");
            migrationBuilder.DropColumn(name: "AuditedBy", table: "Invoices");
            migrationBuilder.DropColumn(name: "IsAudited", table: "Invoices");
            migrationBuilder.DropColumn(name: "LastAuditUnlockReason", table: "Invoices");
            migrationBuilder.DropColumn(name: "RequiresReAudit", table: "Invoices");

            migrationBuilder.DropColumn(name: "AuditedAt", table: "Journals");
            migrationBuilder.DropColumn(name: "AuditedBy", table: "Journals");
            migrationBuilder.DropColumn(name: "IsAudited", table: "Journals");
            migrationBuilder.DropColumn(name: "LastAuditUnlockReason", table: "Journals");
            migrationBuilder.DropColumn(name: "RequiresReAudit", table: "Journals");

            migrationBuilder.DropColumn(name: "IncludeFinancialYear", table: "DocumentSequences");
            migrationBuilder.DropColumn(name: "PaddingLength", table: "DocumentSequences");
            migrationBuilder.DropColumn(name: "Prefix", table: "DocumentSequences");
            migrationBuilder.DropColumn(name: "Separator", table: "DocumentSequences");
            migrationBuilder.DropColumn(name: "StartingNumber", table: "DocumentSequences");
        }
    }
}
