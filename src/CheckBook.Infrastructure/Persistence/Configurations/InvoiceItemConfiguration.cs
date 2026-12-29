using CheckBook.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class InvoiceItemConfiguration : IEntityTypeConfiguration<InvoiceItem>
    {
        public void Configure(EntityTypeBuilder<InvoiceItem> builder)
        {
            builder.HasOne(i => i.Product)
                .WithMany(p => p.InvoiceItems)
                .HasForeignKey(i => new { i.ProductId, i.CompanyId })
                .HasPrincipalKey(p => new { p.Id, p.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(i => i.Invoice)
                .WithMany(i => i.Items)
                .HasForeignKey(i => new { i.InvoiceId, i.CompanyId })
                .HasPrincipalKey(i => new { i.Id, i.CompanyId })
                .OnDelete(DeleteBehavior.Cascade);

            builder.Property(x => x.FreeQuantity).HasColumnType("decimal(18,2)");
            builder.Property(x => x.CessPercent).HasColumnType("decimal(18,2)");
            builder.Property(x => x.CessAmount).HasColumnType("decimal(18,2)");
        }
    }
}
