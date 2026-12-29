using CheckBook.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class CompanyConfiguration : IEntityTypeConfiguration<Company>
    {
        public void Configure(EntityTypeBuilder<Company> builder)
        {
            builder.Property<uint>("xmin").IsRowVersion();
            builder.Property(c => c.PrintTemplateJson).HasColumnType("text");
            builder.HasIndex(c => c.CompanyCode).IsUnique();
        }
    }
}
