using CheckBook.Domain.Accounting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class AccountConfiguration : IEntityTypeConfiguration<Account>
    {
        public void Configure(EntityTypeBuilder<Account> builder)
        {
            builder.HasAlternateKey(x => new { x.Id, x.CompanyId });

            builder.HasOne(a => a.ParentAccount)
                .WithMany(a => a.ChildAccounts)
                .HasForeignKey(a => new { a.ParentAccountId, a.CompanyId })
                .HasPrincipalKey(a => new { a.Id, a.CompanyId })
                .OnDelete(DeleteBehavior.Restrict);

            builder.Property<uint>("xmin").IsRowVersion();
            builder.HasIndex(a => a.CompanyId);
            builder.HasIndex(a => new { a.CompanyId, a.AccountCode })
                .IsUnique()
                .HasDatabaseName("IX_Account_Company_AccountCode")
                .HasFilter("\"IsActive\" = true AND \"AccountCode\" <> ''");
        }
    }
}
