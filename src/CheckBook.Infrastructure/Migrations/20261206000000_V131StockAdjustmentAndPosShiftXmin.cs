using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class V131StockAdjustmentAndPosShiftXmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // StockAdjustments.xmin and PosShifts.xmin are configured as PostgreSQL system concurrency tokens (xid, IsRowVersion).
            // No physical column DDL is required because xmin is a built-in PostgreSQL system column.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // No DDL to revert for PostgreSQL built-in xmin concurrency tokens.
        }
    }
}
