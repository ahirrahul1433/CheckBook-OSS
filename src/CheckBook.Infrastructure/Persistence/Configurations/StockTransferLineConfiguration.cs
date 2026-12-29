using CheckBook.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class StockTransferLineConfiguration : IEntityTypeConfiguration<StockTransferLine>
    {
        public void Configure(EntityTypeBuilder<StockTransferLine> builder)
        {
            builder.HasAlternateKey(x => new { x.Id, x.CompanyId });

            builder.ToTable(tb =>
            {
                tb.HasCheckConstraint("CK_StockTransferLine_Qty", "\"Quantity\" > 0");
                tb.HasCheckConstraint("CK_StockTransferLine_Wh", "\"FromWarehouseId\" != \"ToWarehouseId\"");
            });

            builder.HasOne(l => l.StockTransfer)
                .WithMany(t => t.Lines)
                .HasForeignKey(l => new { l.StockTransferId, l.CompanyId })
                .HasPrincipalKey(t => new { t.Id, t.CompanyId })
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(l => l.Product)
                .WithMany()
                .HasForeignKey(l => new { l.ProductId, l.CompanyId })
                .HasPrincipalKey(p => new { p.Id, p.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(l => l.FromWarehouse)
                .WithMany()
                .HasForeignKey(l => new { l.FromWarehouseId, l.CompanyId })
                .HasPrincipalKey(w => new { w.Id, w.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(l => l.ToWarehouse)
                .WithMany()
                .HasForeignKey(l => new { l.ToWarehouseId, l.CompanyId })
                .HasPrincipalKey(w => new { w.Id, w.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
