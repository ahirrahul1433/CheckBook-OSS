using CheckBook.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class ApprovalRequestConfiguration : IEntityTypeConfiguration<ApprovalRequest>
    {
        public void Configure(EntityTypeBuilder<ApprovalRequest> builder)
        {
            builder.Property(x => x.EntityType).HasMaxLength(30).IsRequired();
            builder.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            builder.Property(x => x.Amount).HasColumnType("decimal(18,2)");
            builder.Property(x => x.RequestedBy).HasMaxLength(100).IsRequired();
            builder.Property(x => x.Status).HasMaxLength(20).IsRequired();
            builder.Property(x => x.ReviewedBy).HasMaxLength(100);
            builder.Property(x => x.ReviewNotes).HasMaxLength(500);
            builder.HasIndex(x => new { x.CompanyId, x.Status, x.RequestedAtUtc });
        }
    }

    public class DocumentAttachmentConfiguration : IEntityTypeConfiguration<DocumentAttachment>
    {
        public void Configure(EntityTypeBuilder<DocumentAttachment> builder)
        {
            builder.Property(x => x.EntityType).HasMaxLength(30).IsRequired();
            builder.Property(x => x.FileName).HasMaxLength(255).IsRequired();
            builder.Property(x => x.StoredFileName).HasMaxLength(255).IsRequired();
            builder.Property(x => x.ContentType).HasMaxLength(100).IsRequired();
            builder.Property(x => x.UploadedBy).HasMaxLength(100).IsRequired();
            builder.HasIndex(x => new { x.CompanyId, x.EntityType, x.EntityId });
        }
    }
}
