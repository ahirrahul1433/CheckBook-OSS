using CheckBook.Domain.Accounting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class JournalConfiguration : IEntityTypeConfiguration<Journal>
    {
        public void Configure(EntityTypeBuilder<Journal> builder)
        {
            builder.HasAlternateKey(x => new { x.Id, x.CompanyId });

            builder.HasOne(j => j.FinancialYear)
                .WithMany(f => f.Journals)
                .HasForeignKey(j => new { j.FinancialYearId, j.CompanyId })
                .HasPrincipalKey(f => new { f.Id, f.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.Property<uint>("xmin").IsRowVersion();
            builder.HasIndex(j => j.CompanyId);
            builder.HasIndex(j => new { j.CompanyId, j.VoucherType, j.InstrumentNo })
                .IsUnique()
                .HasFilter("\"InstrumentNo\" IS NOT NULL AND \"Status\" != 2");
            builder.Property(j => j.AuditedBy).HasMaxLength(100);
            builder.Property(j => j.LastAuditUnlockReason).HasMaxLength(500);

            builder.HasIndex(j => new { j.CompanyId, j.FinancialYearId, j.VoucherType, j.VoucherNo })
                .IsUnique()
                .HasDatabaseName("IX_Journal_Company_Fy_VoucherNo")
                .HasFilter("\"Status\" = 1 AND \"IsReversal\" = false AND \"IsOpening\" = false AND \"VoucherNo\" <> '' AND \"VoucherNo\" <> 'DRAFT'");
        }
    }
}
