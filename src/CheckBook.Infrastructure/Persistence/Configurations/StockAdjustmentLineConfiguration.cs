using CheckBook.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class StockAdjustmentLineConfiguration : IEntityTypeConfiguration<StockAdjustmentLine>
    {
        public void Configure(EntityTypeBuilder<StockAdjustmentLine> builder)
        {
            builder.HasAlternateKey(x => new { x.Id, x.CompanyId });

            builder.HasOne(l => l.StockAdjustment)
                .WithMany(s => s.Lines)
                .HasForeignKey(l => new { l.StockAdjustmentId, l.CompanyId })
                .HasPrincipalKey(s => new { s.Id, s.CompanyId })
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(l => l.Product)
                .WithMany()
                .HasForeignKey(l => new { l.ProductId, l.CompanyId })
                .HasPrincipalKey(p => new { p.Id, p.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
