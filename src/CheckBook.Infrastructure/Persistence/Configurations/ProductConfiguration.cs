using CheckBook.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class ProductConfiguration : IEntityTypeConfiguration<Product>
    {
        public void Configure(EntityTypeBuilder<Product> builder)
        {
            builder.HasAlternateKey(x => new { x.Id, x.CompanyId });
            builder.Property<uint>("xmin").IsRowVersion();
            builder.Property(x => x.CessPercent).HasColumnType("decimal(18,2)");
            builder.HasIndex(x => x.CompanyId);
            builder.HasIndex(p => new { p.CompanyId, p.ProductCode })
                .IsUnique()
                .HasDatabaseName("IX_Product_Company_ProductCode")
                .HasFilter("\"IsActive\" = true AND \"ProductCode\" <> ''");
        }
    }
}
