using CheckBook.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class FIFOAllocationConfiguration : IEntityTypeConfiguration<FIFOAllocation>
    {
        public void Configure(EntityTypeBuilder<FIFOAllocation> builder)
        {
            builder.HasOne(f => f.SaleInvoiceItem)
                .WithMany(i => i.FIFOAllocations)
                .HasForeignKey(f => new { f.SaleInvoiceItemId, f.CompanyId })
                .HasPrincipalKey(i => new { i.Id, i.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(f => f.InventoryLayer)
                .WithMany()
                .HasForeignKey(f => new { f.InventoryLayerId, f.CompanyId })
                .HasPrincipalKey(i => new { i.Id, i.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(f => f.StockAdjustmentLine)
                .WithMany(l => l.FIFOAllocations)
                .HasForeignKey(f => new { f.StockAdjustmentLineId, f.CompanyId })
                .HasPrincipalKey(l => new { l.Id, l.CompanyId })
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(f => f.StockTransferLine)
                .WithMany()
                .HasForeignKey(f => new { f.StockTransferLineId, f.CompanyId })
                .HasPrincipalKey(stl => new { stl.Id, stl.CompanyId })
                .OnDelete(DeleteBehavior.Cascade);

            builder.ToTable(tb => tb.HasCheckConstraint(
                "CK_FIFOAllocation_Source",
                "(\"SaleInvoiceItemId\" IS NOT NULL AND \"StockAdjustmentLineId\" IS NULL AND \"StockTransferLineId\" IS NULL) OR (\"SaleInvoiceItemId\" IS NULL AND \"StockAdjustmentLineId\" IS NOT NULL AND \"StockTransferLineId\" IS NULL) OR (\"SaleInvoiceItemId\" IS NULL AND \"StockAdjustmentLineId\" IS NULL AND \"StockTransferLineId\" IS NOT NULL)"));
        }
    }
}
