using CheckBook.Domain.Accounting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class JournalLineConfiguration : IEntityTypeConfiguration<JournalLine>
    {
        public void Configure(EntityTypeBuilder<JournalLine> builder)
        {
            builder.HasOne(j => j.Account)
                .WithMany()
                .HasForeignKey(j => new { j.AccountId, j.CompanyId })
                .HasPrincipalKey(a => new { a.Id, a.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(jl => jl.Journal)
                .WithMany(j => j.Lines)
                .HasForeignKey(jl => new { jl.JournalId, jl.CompanyId })
                .HasPrincipalKey(j => new { j.Id, j.CompanyId })
                .OnDelete(DeleteBehavior.Cascade);
        }
    }
}

