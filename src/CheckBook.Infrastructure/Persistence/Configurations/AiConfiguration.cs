using CheckBook.Domain.AI;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class AiDraftSuggestionConfiguration : IEntityTypeConfiguration<AiDraftSuggestion>
    {
        public void Configure(EntityTypeBuilder<AiDraftSuggestion> builder)
        {
            builder.Property<uint>("xmin").IsRowVersion();
            builder.Property(x => x.CompanyId).IsRequired();
            builder.Property(x => x.SourceHash).HasMaxLength(64).IsRequired();
            builder.Property(x => x.BankAccountHint).HasMaxLength(64);
            builder.Property(x => x.ExternalReference).HasMaxLength(128);
            builder.Property(x => x.SourcePreview).HasMaxLength(500).IsRequired();
            builder.Property(x => x.Summary).HasMaxLength(1000).IsRequired();
            builder.Property(x => x.ConfidenceScore).HasPrecision(5, 4);
            builder.Property(x => x.RejectionReason).HasMaxLength(500);
            builder.Property(x => x.CreatedEntityType).HasMaxLength(64);
            builder.Property(x => x.CreatedBy).HasMaxLength(100);
            builder.Property(x => x.ReviewedBy).HasMaxLength(100);

            builder.HasIndex(x => new { x.CompanyId, x.SourceHash }).IsUnique();
            builder.HasIndex(x => new { x.CompanyId, x.ExternalReference })
                .IsUnique()
                .HasFilter("\"ExternalReference\" IS NOT NULL");
        }
    }

    public class CompanyAiSettingConfiguration : IEntityTypeConfiguration<CompanyAiSetting>
    {
        public void Configure(EntityTypeBuilder<CompanyAiSetting> builder)
        {
            builder.Property<uint>("xmin").IsRowVersion();
            builder.Property(x => x.CompanyId).IsRequired();
            builder.Property(x => x.EncryptedApiKey).HasMaxLength(2000);
            builder.Property(x => x.ModelName).HasMaxLength(128);
            builder.Property(x => x.CustomEndpointUrl).HasMaxLength(500);
            builder.Property(x => x.UpdatedBy).HasMaxLength(100);
            builder.HasIndex(x => x.CompanyId).IsUnique();
        }
    }
}
