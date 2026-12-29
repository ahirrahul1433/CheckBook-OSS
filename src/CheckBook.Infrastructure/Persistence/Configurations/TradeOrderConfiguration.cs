using CheckBook.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class TradeOrderConfiguration : IEntityTypeConfiguration<TradeOrder>
    {
        public void Configure(EntityTypeBuilder<TradeOrder> builder)
        {
            builder.ToTable(tb => tb.HasCheckConstraint(
                "CK_TradeOrders_WarehouseCompany",
                "(\"WarehouseId\" IS NULL OR \"CompanyId\" IS NOT NULL)"));

            builder.HasAlternateKey(x => new { x.Id, x.CompanyId });
            builder.HasIndex(x => new { x.CompanyId, x.OrderNo }).IsUnique();

            builder.Property(x => x.OrderType).HasMaxLength(30).IsRequired();
            builder.Property(x => x.OrderNo).HasMaxLength(50).IsRequired();
            builder.Property(x => x.Status).HasMaxLength(30).IsRequired();
            builder.Property(x => x.GrossAmount).HasColumnType("decimal(18,2)");
            builder.Property(x => x.DiscountAmount).HasColumnType("decimal(18,2)");
            builder.Property(x => x.TaxAmount).HasColumnType("decimal(18,2)");
            builder.Property(x => x.NetAmount).HasColumnType("decimal(18,2)");

            builder.HasOne(x => x.FinancialYear)
                .WithMany()
                .HasForeignKey(x => new { x.FinancialYearId, x.CompanyId })
                .HasPrincipalKey(f => new { f.Id, f.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.Party)
                .WithMany()
                .HasForeignKey(x => new { x.PartyId, x.CompanyId })
                .HasPrincipalKey(p => new { p.Id, p.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.Warehouse)
                .WithMany()
                .HasForeignKey(x => new { x.WarehouseId, x.CompanyId })
                .HasPrincipalKey(w => new { w.Id, w.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.ConvertedInvoice)
                .WithMany()
                .HasForeignKey(x => new { x.ConvertedInvoiceId, x.CompanyId })
                .HasPrincipalKey(inv => new { inv.Id, inv.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class TradeOrderItemConfiguration : IEntityTypeConfiguration<TradeOrderItem>
    {
        public void Configure(EntityTypeBuilder<TradeOrderItem> builder)
        {
            builder.Property(x => x.CompanyId).IsRequired();
            builder.Property(x => x.Quantity).HasColumnType("decimal(18,2)");
            builder.Property(x => x.FreeQuantity).HasColumnType("decimal(18,2)");
            builder.Property(x => x.Rate).HasColumnType("decimal(18,2)");
            builder.Property(x => x.Discount).HasColumnType("decimal(18,2)");
            builder.Property(x => x.GSTPercent).HasColumnType("decimal(18,2)");
            builder.Property(x => x.TaxAmount).HasColumnType("decimal(18,2)");
            builder.Property(x => x.LineTotal).HasColumnType("decimal(18,2)");

            builder.HasOne(x => x.TradeOrder)
                .WithMany(o => o.Items)
                .HasForeignKey(x => new { x.TradeOrderId, x.CompanyId })
                .HasPrincipalKey(o => new { o.Id, o.CompanyId })
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(x => x.Product)
                .WithMany()
                .HasForeignKey(x => new { x.ProductId, x.CompanyId })
                .HasPrincipalKey(p => new { p.Id, p.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
