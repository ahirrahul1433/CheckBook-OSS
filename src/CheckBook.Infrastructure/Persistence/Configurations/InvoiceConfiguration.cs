using CheckBook.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
    {
        public void Configure(EntityTypeBuilder<Invoice> builder)
        {
            builder.HasAlternateKey(x => new { x.Id, x.CompanyId });

            builder.HasOne(i => i.FinancialYear)
                .WithMany(f => f.Invoices)
                .HasForeignKey(i => new { i.FinancialYearId, i.CompanyId })
                .HasPrincipalKey(f => new { f.Id, f.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(i => i.Party)
                .WithMany()
                .HasForeignKey(i => new { i.PartyId, i.CompanyId })
                .HasPrincipalKey(p => new { p.Id, p.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(i => i.Journal)
                .WithMany()
                .HasForeignKey(i => new { i.JournalId, i.CompanyId })
                .HasPrincipalKey(j => new { j.Id, j.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.Property<uint>("xmin").IsRowVersion();

            builder.Property(x => x.AdditionalChargesTotal).HasColumnType("decimal(18,2)");
            builder.Property(x => x.CessAmount).HasColumnType("decimal(18,2)");
            builder.Property(x => x.LutNumber).HasMaxLength(50);
            builder.Property(x => x.Irn).HasMaxLength(100);
            builder.Property(x => x.AckNo).HasMaxLength(50);
            builder.Property(x => x.SignedQrCode).HasMaxLength(4000);
            builder.Property(x => x.EInvoiceStatus).HasMaxLength(20);
            builder.Property(x => x.ImsAction).HasMaxLength(20);
            builder.Property(x => x.AuditedBy).HasMaxLength(100);
            builder.Property(x => x.LastAuditUnlockReason).HasMaxLength(500);
            builder.Property(x => x.DocumentNo).HasMaxLength(100);

            builder.HasIndex(i => new { i.CompanyId, i.PartyId, i.DocumentNo })
                .HasDatabaseName("IX_Invoice_CompanyPartyDocumentNo");

            builder.HasIndex(i => new { i.CompanyId, i.PartyId, i.InvoiceNo })
                .HasDatabaseName("IX_Invoice_DuplicatePurchase")
                .IsUnique()
                .HasFilter("\"InvoiceType\" = 'Purchase' AND \"IsCancelled\" = false");

            builder.HasIndex(i => new { i.CompanyId, i.FinancialYearId, i.InvoiceType, i.InvoiceNo })
                .IsUnique()
                .HasDatabaseName("IX_Invoice_Company_Fy_Type_InvoiceNo")
                .HasFilter("\"IsCancelled\" = false AND \"InvoiceNo\" <> ''");
        }
    }
}
