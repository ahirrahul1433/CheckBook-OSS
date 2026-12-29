using CheckBook.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class PosShiftConfiguration : IEntityTypeConfiguration<PosShift>
    {
        public void Configure(EntityTypeBuilder<PosShift> builder)
        {
            builder.Property<uint>("xmin").IsRowVersion();
            builder.Property(x => x.CashierUserName).HasMaxLength(100).IsRequired();
            builder.Property(x => x.Status).HasMaxLength(20).IsRequired();
            builder.Property(x => x.Notes).HasMaxLength(500);
            builder.Property(x => x.OpeningCash).HasColumnType("decimal(18,2)");
            builder.Property(x => x.ExpectedCash).HasColumnType("decimal(18,2)");
            builder.Property(x => x.ActualCash).HasColumnType("decimal(18,2)");
            builder.Property(x => x.Variance).HasColumnType("decimal(18,2)");
            builder.Property(x => x.CashSalesTotal).HasColumnType("decimal(18,2)");
            builder.Property(x => x.UpiSalesTotal).HasColumnType("decimal(18,2)");
            builder.Property(x => x.CardSalesTotal).HasColumnType("decimal(18,2)");

            builder.HasIndex(x => new { x.CompanyId, x.Status });
            builder.HasIndex(x => x.CompanyId)
                .HasDatabaseName("IX_PosShifts_CompanyId_OpenUnique")
                .IsUnique()
                .HasFilter("\"Status\" = 'Open'");
        }
    }

    public class RecurringInvoiceConfiguration : IEntityTypeConfiguration<RecurringInvoice>
    {
        public void Configure(EntityTypeBuilder<RecurringInvoice> builder)
        {
            builder.ToTable(tb => tb.HasCheckConstraint(
                "CK_RecurringInvoices_WarehouseCompany",
                "(\"WarehouseId\" IS NULL OR \"CompanyId\" IS NOT NULL)"));

            builder.Property(x => x.TemplateName).HasMaxLength(150).IsRequired();
            builder.Property(x => x.Frequency).HasMaxLength(20).IsRequired();
            builder.Property(x => x.ItemsJson).IsRequired();
            builder.HasIndex(x => new { x.CompanyId, x.IsActive, x.NextRunDate });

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
        }
    }

    public class InvoiceChargeConfiguration : IEntityTypeConfiguration<InvoiceCharge>
    {
        public void Configure(EntityTypeBuilder<InvoiceCharge> builder)
        {
            builder.Property(x => x.CompanyId).IsRequired();
            builder.Property(x => x.ChargeName).HasMaxLength(100).IsRequired();
            builder.Property(x => x.ChargeType).HasMaxLength(30).IsRequired();
            builder.Property(x => x.Amount).HasColumnType("decimal(18,2)");
            builder.Property(x => x.GSTPercent).HasColumnType("decimal(18,2)");
            builder.Property(x => x.TaxAmount).HasColumnType("decimal(18,2)");

            builder.HasOne(x => x.Invoice)
                .WithMany(i => i.AdditionalCharges)
                .HasForeignKey(x => new { x.InvoiceId, x.CompanyId })
                .HasPrincipalKey(i => new { i.Id, i.CompanyId })
                .OnDelete(DeleteBehavior.Cascade);
        }
    }
}
