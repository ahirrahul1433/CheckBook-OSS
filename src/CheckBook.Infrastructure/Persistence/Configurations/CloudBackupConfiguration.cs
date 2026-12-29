using CheckBook.Domain.Administration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CheckBook.Infrastructure.Persistence.Configurations
{
    public class CloudBackupConfigConfiguration : IEntityTypeConfiguration<CloudBackupConfig>
    {
        public void Configure(EntityTypeBuilder<CloudBackupConfig> builder)
        {
            builder.HasKey(x => x.Id);
            builder.Property(x => x.Id).ValueGeneratedNever();
            builder.Property(x => x.Provider).HasMaxLength(32).IsRequired();
            builder.Property(x => x.GoogleAccountEmail).HasMaxLength(256);
            builder.Property(x => x.DriveFolderId).HasMaxLength(128);
            builder.Property(x => x.EncryptedRefreshToken).HasMaxLength(2000);
            builder.Property(x => x.AutoBackupEnabled).HasDefaultValue(true);
            builder.Property(x => x.DailyRetention).HasDefaultValue(7);
            builder.Property(x => x.WeeklyRetention).HasDefaultValue(4);
            builder.Property(x => x.MonthlyRetention).HasDefaultValue(12);
            builder.Property(x => x.LastRunStatus).HasMaxLength(20).IsRequired();
            builder.Property(x => x.LastErrorMessage).HasMaxLength(1000);
            builder.Property(x => x.UpdatedBy).HasMaxLength(100);
        }
    }

    public class CloudBackupRecordConfiguration : IEntityTypeConfiguration<CloudBackupRecord>
    {
        public void Configure(EntityTypeBuilder<CloudBackupRecord> builder)
        {
            builder.HasKey(x => x.Id);
            builder.Property(x => x.FileName).HasMaxLength(255).IsRequired();
            builder.Property(x => x.DriveFileId).HasMaxLength(128);
            builder.Property(x => x.Sha256Hash).HasMaxLength(64).IsRequired();
            builder.Property(x => x.RetentionTier).HasMaxLength(20).IsRequired();
            builder.Property(x => x.Status).HasMaxLength(20).IsRequired();
            builder.Property(x => x.ErrorMessage).HasMaxLength(1000);
            builder.Property(x => x.TriggeredBy).HasMaxLength(20).IsRequired();

            builder.HasIndex(x => x.CreatedAtUtc);
            builder.HasIndex(x => new { x.Status, x.CreatedAtUtc });
        }
    }
}
