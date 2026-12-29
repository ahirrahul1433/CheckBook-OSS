using CheckBook.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class PartyAliasConfiguration : IEntityTypeConfiguration<PartyAlias>
    {
        public void Configure(EntityTypeBuilder<PartyAlias> builder)
        {
            builder.HasKey(pa => pa.Id);

            builder.Property(pa => pa.AliasName)
                .HasMaxLength(200)
                .IsRequired();

            builder.Property(pa => pa.NormalizedAlias)
                .HasMaxLength(200)
                .IsRequired();

            builder.Property(pa => pa.SourceTag)
                .HasMaxLength(64);

            builder.HasOne(pa => pa.Party)
                .WithMany(p => p.Aliases)
                .HasForeignKey(pa => new { pa.PartyId, pa.CompanyId })
                .HasPrincipalKey(p => new { p.Id, p.CompanyId })
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasIndex(pa => new { pa.CompanyId, pa.NormalizedAlias });
        }
    }
}
