using CheckBook.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class InventoryLayerConfiguration : IEntityTypeConfiguration<InventoryLayer>
    {
        public void Configure(EntityTypeBuilder<InventoryLayer> builder)
        {
            builder.HasAlternateKey(x => new { x.Id, x.CompanyId });

            builder.HasOne(l => l.Product)
                .WithMany(p => p.InventoryLayers)
                .HasForeignKey(l => new { l.ProductId, l.CompanyId })
                .HasPrincipalKey(p => new { p.Id, p.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(l => l.FinancialYear)
                .WithMany(f => f.InventoryLayers)
                .HasForeignKey(l => new { l.FinancialYearId, l.CompanyId })
                .HasPrincipalKey(f => new { f.Id, f.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(l => l.InvoiceItem)
                .WithMany(i => i.InventoryLayers)
                .HasForeignKey(l => new { l.InvoiceItemId, l.CompanyId })
                .HasPrincipalKey(i => new { i.Id, i.CompanyId })
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(l => l.StockAdjustmentLine)
                .WithMany(l => l.InventoryLayers)
                .HasForeignKey(l => new { l.StockAdjustmentLineId, l.CompanyId })
                .HasPrincipalKey(l => new { l.Id, l.CompanyId })
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(l => l.StockTransferLine)
                .WithMany()
                .HasForeignKey(l => new { l.StockTransferLineId, l.CompanyId })
                .HasPrincipalKey(stl => new { stl.Id, stl.CompanyId })
                .OnDelete(DeleteBehavior.Cascade);

            builder.ToTable(tb => tb.HasCheckConstraint(
                "CK_InventoryLayer_Source",
                "(\"InvoiceItemId\" IS NOT NULL AND \"StockAdjustmentLineId\" IS NULL AND \"StockTransferLineId\" IS NULL) OR (\"InvoiceItemId\" IS NULL AND \"StockAdjustmentLineId\" IS NOT NULL AND \"StockTransferLineId\" IS NULL) OR (\"InvoiceItemId\" IS NULL AND \"StockAdjustmentLineId\" IS NULL AND \"StockTransferLineId\" IS NOT NULL)"));
        }
    }
}
