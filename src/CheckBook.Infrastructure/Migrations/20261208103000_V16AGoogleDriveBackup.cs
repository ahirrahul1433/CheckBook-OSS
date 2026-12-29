using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CheckBook.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class V16AGoogleDriveBackup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CloudBackupConfigs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    IsConnected = table.Column<bool>(type: "boolean", nullable: false),
                    Provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    GoogleAccountEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    DriveFolderId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    EncryptedRefreshToken = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    AutoBackupEnabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    DailyRetention = table.Column<int>(type: "integer", nullable: false, defaultValue: 7),
                    WeeklyRetention = table.Column<int>(type: "integer", nullable: false, defaultValue: 4),
                    MonthlyRetention = table.Column<int>(type: "integer", nullable: false, defaultValue: 12),
                    LastBackupAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastRunStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    LastErrorMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ConsecutiveFailures = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CloudBackupConfigs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CloudBackupRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    DriveFileId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Sha256Hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EncryptedSizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    RetentionTier = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ErrorMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    TriggeredBy = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CloudBackupRecords", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CloudBackupRecords_CreatedAtUtc",
                table: "CloudBackupRecords",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_CloudBackupRecords_Status_CreatedAtUtc",
                table: "CloudBackupRecords",
                columns: new[] { "Status", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CloudBackupConfigs");

            migrationBuilder.DropTable(
                name: "CloudBackupRecords");
        }
    }
}
