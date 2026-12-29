using CheckBook.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class StockAdjustmentConfiguration : IEntityTypeConfiguration<StockAdjustment>
    {
        public void Configure(EntityTypeBuilder<StockAdjustment> builder)
        {
            builder.HasAlternateKey(x => new { x.Id, x.CompanyId });
            builder.Property<uint>("xmin").IsRowVersion();

            builder.HasOne(s => s.FinancialYear)
                .WithMany()
                .HasForeignKey(s => new { s.FinancialYearId, s.CompanyId })
                .HasPrincipalKey(f => new { f.Id, f.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
