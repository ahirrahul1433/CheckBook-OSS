using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Sprint3C_Banking_ChequeReconciliation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ClearingDate",
                table: "Journals",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "InstrumentDate",
                table: "Journals",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InstrumentNo",
                table: "Journals",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InstrumentType",
                table: "Journals",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsReconciled",
                table: "Journals",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ClearingDate",
                table: "Journals");

            migrationBuilder.DropColumn(
                name: "InstrumentDate",
                table: "Journals");

            migrationBuilder.DropColumn(
                name: "InstrumentNo",
                table: "Journals");

            migrationBuilder.DropColumn(
                name: "InstrumentType",
                table: "Journals");

            migrationBuilder.DropColumn(
                name: "IsReconciled",
                table: "Journals");
        }
    }
}
