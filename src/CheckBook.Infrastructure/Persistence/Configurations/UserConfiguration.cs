using CheckBook.Domain.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class UserConfiguration : IEntityTypeConfiguration<User>
    {
        public void Configure(EntityTypeBuilder<User> builder)
        {
            builder.HasIndex(u => u.UserName)
                .HasDatabaseName("IX_Users_UserName_Active")
                .IsUnique()
                .HasFilter("\"IsActive\" = true");
            builder.Property<uint>("xmin").IsRowVersion();
        }
    }
}
