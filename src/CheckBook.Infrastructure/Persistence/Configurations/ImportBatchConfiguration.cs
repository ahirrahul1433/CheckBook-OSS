using CheckBook.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class ImportBatchConfiguration : IEntityTypeConfiguration<ImportBatch>
    {
        public void Configure(EntityTypeBuilder<ImportBatch> builder)
        {
            builder.HasKey(b => b.Id);

            builder.Property(b => b.EntityType)
                .HasMaxLength(50)
                .IsRequired();

            builder.Property(b => b.FileName)
                .HasMaxLength(260)
                .IsRequired();

            builder.Property(b => b.FileHash)
                .HasMaxLength(128);

            builder.Property(b => b.IdempotencyKey)
                .HasMaxLength(128);

            builder.Property(b => b.Status)
                .HasMaxLength(32)
                .IsRequired();

            builder.Property(b => b.CreatedBy)
                .HasMaxLength(128);

            builder.Property(b => b.TotalOpeningDebit)
                .HasPrecision(18, 2);

            builder.Property(b => b.TotalOpeningCredit)
                .HasPrecision(18, 2);

            builder.HasIndex(b => new { b.CompanyId, b.IdempotencyKey })
                .IsUnique()
                .HasFilter("\"IdempotencyKey\" IS NOT NULL AND \"IdempotencyKey\" <> ''");
        }
    }
}
