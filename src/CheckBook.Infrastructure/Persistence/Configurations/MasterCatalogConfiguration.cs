using CheckBook.Domain.Accounting;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class AccountGroupConfiguration : IEntityTypeConfiguration<AccountGroup>
    {
        public void Configure(EntityTypeBuilder<AccountGroup> builder)
        {
            builder.HasIndex(x => new { x.CompanyId, x.GroupName })
                .IsUnique()
                .HasFilter("\"IsActive\" = true");
        }
    }

    public class ProductCategoryConfiguration : IEntityTypeConfiguration<ProductCategory>
    {
        public void Configure(EntityTypeBuilder<ProductCategory> builder)
        {
            builder.HasIndex(x => new { x.CompanyId, x.Name })
                .IsUnique()
                .HasFilter("\"IsActive\" = true");
        }
    }

    public class ProductGroupConfiguration : IEntityTypeConfiguration<ProductGroup>
    {
        public void Configure(EntityTypeBuilder<ProductGroup> builder)
        {
            builder.HasIndex(x => new { x.CompanyId, x.Name })
                .IsUnique()
                .HasFilter("\"IsActive\" = true");
        }
    }

    public class PartyPriceListConfiguration : IEntityTypeConfiguration<PartyPriceList>
    {
        public void Configure(EntityTypeBuilder<PartyPriceList> builder)
        {
            builder.Property(x => x.CompanyId).IsRequired();
            builder.Property(x => x.CustomRate).HasColumnType("decimal(18,2)");
            builder.Property(x => x.SchemeBuyQty).HasColumnType("decimal(18,2)");
            builder.Property(x => x.SchemeFreeQty).HasColumnType("decimal(18,2)");

            builder.HasIndex(x => new { x.CompanyId, x.PartyId, x.ProductId })
                .IsUnique()
                .HasFilter("\"IsActive\" = true");

            builder.HasOne(x => x.Company)
                .WithMany()
                .HasForeignKey(x => x.CompanyId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(x => x.Party)
                .WithMany()
                .HasForeignKey(x => new { x.PartyId, x.CompanyId })
                .HasPrincipalKey(p => new { p.Id, p.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.Product)
                .WithMany()
                .HasForeignKey(x => new { x.ProductId, x.CompanyId })
                .HasPrincipalKey(p => new { p.Id, p.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
