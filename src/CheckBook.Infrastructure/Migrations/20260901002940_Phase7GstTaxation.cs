using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Phase7GstTaxation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RegistrationType",
                table: "Parties",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "GstReconciliationStatus",
                table: "Invoices",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "NoteReason",
                table: "Invoices",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PlaceOfSupply",
                table: "Invoices",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "ItcEligibility",
                table: "InvoiceItems",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "RegistrationType",
                table: "Companies",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "GstPeriods",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CompanyId = table.Column<int>(type: "integer", nullable: true),
                    FinancialYearId = table.Column<int>(type: "integer", nullable: false),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    Month = table.Column<int>(type: "integer", nullable: false),
                    StartDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsClosed = table.Column<bool>(type: "boolean", nullable: false),
                    ClosedBy = table.Column<string>(type: "text", nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GstPeriods", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GstPeriods_FinancialYears_FinancialYearId_CompanyId",
                        columns: x => new { x.FinancialYearId, x.CompanyId },
                        principalTable: "FinancialYears",
                        principalColumns: new[] { "Id", "CompanyId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GstPeriods_CompanyId_Year_Month",
                table: "GstPeriods",
                columns: new[] { "CompanyId", "Year", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GstPeriods_FinancialYearId_CompanyId",
                table: "GstPeriods",
                columns: new[] { "FinancialYearId", "CompanyId" });

            migrationBuilder.Sql(@"
UPDATE ""Parties"" SET ""RegistrationType"" = 1;
UPDATE ""Companies"" SET ""RegistrationType"" = 1;
UPDATE ""Invoices"" SET ""GstReconciliationStatus"" = 1;
UPDATE ""InvoiceItems"" SET ""ItcEligibility"" = 1;

UPDATE ""Invoices"" i 
SET ""PlaceOfSupply"" = 
  CASE WHEN i.""InvoiceType"" = 'Purchase' THEN c.""StateCode"" 
       ELSE p.""StateCode"" END
FROM ""Parties"" p, ""Companies"" c
WHERE i.""PartyId"" = p.""Id"" AND i.""CompanyId"" = c.""Id"";

DO $$
DECLARE
    fy RECORD;
    d TIMESTAMP WITH TIME ZONE;
    i INT;
BEGIN
    FOR fy IN SELECT ""Id"", ""CompanyId"", ""StartDate"" FROM ""FinancialYears"" LOOP
        FOR i IN 0..11 LOOP
            d := (fy.""StartDate"" + (i || ' months')::interval);
            INSERT INTO ""GstPeriods"" (""CompanyId"", ""FinancialYearId"", ""Year"", ""Month"", ""StartDate"", ""EndDate"", ""IsClosed"")
            VALUES (
                fy.""CompanyId"", 
                fy.""Id"", 
                EXTRACT(YEAR FROM d), 
                EXTRACT(MONTH FROM d), 
                DATE_TRUNC('month', d), 
                (DATE_TRUNC('month', d) + INTERVAL '1 month' - INTERVAL '1 microsecond'), 
                false
            ) ON CONFLICT (""CompanyId"", ""Year"", ""Month"") DO NOTHING;
        END LOOP;
    END LOOP;
END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GstPeriods");

            migrationBuilder.DropColumn(
                name: "RegistrationType",
                table: "Parties");

            migrationBuilder.DropColumn(
                name: "GstReconciliationStatus",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "NoteReason",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "PlaceOfSupply",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "ItcEligibility",
                table: "InvoiceItems");

            migrationBuilder.DropColumn(
                name: "RegistrationType",
                table: "Companies");
        }
    }
}
