using CheckBook.Domain.Accounting;
using CheckBook.Domain.Taxation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class GstPeriodConfiguration : IEntityTypeConfiguration<GstPeriod>
    {
        public void Configure(EntityTypeBuilder<GstPeriod> builder)
        {
            builder.HasIndex(g => new { g.CompanyId, g.Year, g.Month }).IsUnique();

            builder.HasOne<FinancialYear>()
                .WithMany()
                .HasForeignKey(g => new { g.FinancialYearId, g.CompanyId })
                .HasPrincipalKey(f => new { f.Id, f.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class FixedAssetConfiguration : IEntityTypeConfiguration<FixedAsset>
    {
        public void Configure(EntityTypeBuilder<FixedAsset> builder)
        {
            builder.Property(x => x.AssetName).HasMaxLength(150).IsRequired();
            builder.Property(x => x.AssetBlock).HasMaxLength(40).IsRequired();
            builder.Property(x => x.DepreciationRate).HasColumnType("decimal(18,2)");
            builder.Property(x => x.PurchaseCost).HasColumnType("decimal(18,2)");
            builder.Property(x => x.AccumulatedDepreciation).HasColumnType("decimal(18,2)");
            builder.Property(x => x.WrittenDownValue).HasColumnType("decimal(18,2)");

            builder.HasOne(x => x.Company)
                .WithMany()
                .HasForeignKey(x => x.CompanyId)
                .OnDelete(DeleteBehavior.Cascade);
        }
    }
}
