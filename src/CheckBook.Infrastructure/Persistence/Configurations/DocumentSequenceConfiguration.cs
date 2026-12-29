using CheckBook.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class DocumentSequenceConfiguration : IEntityTypeConfiguration<DocumentSequence>
    {
        public void Configure(EntityTypeBuilder<DocumentSequence> builder)
        {
            builder.HasIndex(d => new { d.CompanyId, d.FinancialYearId, d.DocumentType }).IsUnique();
            builder.Property(x => x.RowVersion).IsRowVersion(); // Was [Timestamp]
            builder.Property(x => x.Prefix).HasMaxLength(20);
            builder.Property(x => x.Separator).HasMaxLength(5).HasDefaultValue("/");
            builder.Property(x => x.IncludeFinancialYear).HasDefaultValue(true);
            builder.Property(x => x.PaddingLength).HasDefaultValue(4);
            builder.Property(x => x.StartingNumber).HasDefaultValue(1L);
        }
    }
}
