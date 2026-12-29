using CheckBook.Application.Administration.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Common;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Administration.Services
{
    /// <summary>
    /// Runs an automated atomic rolling ZIP backup every night at 23:45 IST (Asia/Kolkata)
    /// for all active companies when enabled via Backup:AutoScheduleEnabled.
    /// </summary>
    public class RollingBackupHostedService : BackgroundService
    {
        public const int TargetHourIst = 23;
        public const int TargetMinuteIst = 45;
        public const int DefaultDirtyCheckIntervalMinutes = 2;
        public const int DefaultPeriodicCloudBackupMinutes = 15;

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IConfiguration _configuration;
        private readonly IHostEnvironment _hostEnvironment;
        private readonly ILogger<RollingBackupHostedService> _logger;
        private readonly IBackupChangeTracker? _changeTracker;
        private DateTime? _lastPeriodicAttemptUtc;
        private int _consecutivePeriodicFailures;

        public RollingBackupHostedService(
            IServiceScopeFactory scopeFactory,
            IConfiguration configuration,
            IHostEnvironment hostEnvironment,
            ILogger<RollingBackupHostedService> logger,
            IBackupChangeTracker? changeTracker = null)
        {
            _scopeFactory = scopeFactory;
            _configuration = configuration;
            _hostEnvironment = hostEnvironment;
            _logger = logger;
            _changeTracker = changeTracker;
        }

        public static bool IsScheduleEnabled(IConfiguration configuration, string? environmentName)
        {
            ArgumentNullException.ThrowIfNull(configuration);

            var explicitFlag = configuration.GetValue<bool?>("Backup:AutoScheduleEnabled");
            if (explicitFlag.HasValue)
            {
                return explicitFlag.Value;
            }

            if (string.Equals(environmentName, "Testing", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var renderFlag = configuration["RENDER"] ?? Environment.GetEnvironmentVariable("RENDER");
            if (!string.IsNullOrWhiteSpace(renderFlag))
            {
                return false;
            }

            return true;
        }

        public static TimeSpan ComputeNextRunDelay(
            DateTime utcNow,
            int targetHourIst = TargetHourIst,
            int targetMinuteIst = TargetMinuteIst)
        {
            var istZone = DatabaseBackupService.ResolveIstTimeZone();
            var utc = utcNow.Kind == DateTimeKind.Utc
                ? utcNow
                : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
            var istNow = TimeZoneInfo.ConvertTimeFromUtc(utc, istZone);

            var targetIst = new DateTime(
                istNow.Year,
                istNow.Month,
                istNow.Day,
                targetHourIst,
                targetMinuteIst,
                0,
                DateTimeKind.Unspecified);

            if (istNow >= targetIst)
            {
                targetIst = targetIst.AddDays(1);
            }

            var targetUtc = TimeZoneInfo.ConvertTimeToUtc(targetIst, istZone);
            var delay = targetUtc - utc;
            return delay < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : delay;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!IsScheduleEnabled(_configuration, _hostEnvironment.EnvironmentName))
            {
                _logger.LogInformation(
                    "Nightly rolling backup scheduler is disabled (Environment={Environment}).",
                    _hostEnvironment.EnvironmentName);
                return;
            }

            int dirtyCheckMinutes = Math.Clamp(
                _configuration.GetValue<int?>("Backup:DirtyCheckIntervalMinutes") ?? DefaultDirtyCheckIntervalMinutes,
                1,
                15);
            int periodicCloudMinutes = Math.Clamp(
                _configuration.GetValue<int?>("Backup:PeriodicCloudBackupMinutes") ?? DefaultPeriodicCloudBackupMinutes,
                15,
                30);

            _logger.LogInformation(
                "Backup scheduler started (nightly: 23:45 IST, dirty-check: {DirtyMin}m, periodic cloud backup: {PeriodicMin}m).",
                dirtyCheckMinutes,
                periodicCloudMinutes);

            var nextNightlyUtc = DateTime.UtcNow + ComputeNextRunDelay(DateTime.UtcNow);
            await TryFlushPendingCloudUploadsAsync(stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMinutes(dirtyCheckMinutes), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }

                if (stoppingToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    await TryFlushPendingCloudUploadsAsync(stoppingToken);

                    if (DateTime.UtcNow >= nextNightlyUtc)
                    {
                        await ExecuteScheduledBackupsAsync(stoppingToken);
                        nextNightlyUtc = DateTime.UtcNow + ComputeNextRunDelay(DateTime.UtcNow);
                        continue;
                    }

                    await TryRunPeriodicDirtyCloudBackupAsync(TimeSpan.FromMinutes(periodicCloudMinutes), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unhandled error in backup scheduler iteration; continuing.");
                }
            }
        }

        public async Task ExecuteScheduledBackupsAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                InitializeSystemContext(scope.ServiceProvider, "NightlyScheduler");
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var backupService = scope.ServiceProvider.GetRequiredService<IDatabaseBackupService>();

                var activeCompanies = await db.Companies
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(c => c.IsActive)
                    .OrderBy(c => c.Id)
                    .Select(c => new { c.Id, c.CompanyCode })
                    .ToListAsync(cancellationToken);

                bool anyLocalSucceeded = false;
                CheckBook.Application.Administration.DTOs.BackupFileDto? allBackup = null;

                if (activeCompanies.Count == 0)
                {
                    allBackup = await backupService.CreateBackupAsync(null, "NightlyScheduler");
                    anyLocalSucceeded = true;
                    _logger.LogInformation(
                        "Nightly rolling backup completed for ALL companies: {FileName} ({SizeBytes} bytes).",
                        allBackup.FileName,
                        allBackup.SizeBytes);
                }
                else
                {
                    foreach (var company in activeCompanies)
                    {
                        if (cancellationToken.IsCancellationRequested) break;

                        try
                        {
                            var created = await backupService.CreateBackupAsync(company.Id, "NightlyScheduler");
                            anyLocalSucceeded = true;
                            _logger.LogInformation(
                                "Nightly rolling backup completed for CompanyId={CompanyId} ({CompanyCode}): {FileName} ({SizeBytes} bytes).",
                                company.Id,
                                string.IsNullOrWhiteSpace(company.CompanyCode) ? $"COMP{company.Id}" : company.CompanyCode,
                                created.FileName,
                                created.SizeBytes);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(
                                ex,
                                "Nightly rolling backup failed for CompanyId={CompanyId}.",
                                company.Id);
                        }
                    }
                }

                if (anyLocalSucceeded && !cancellationToken.IsCancellationRequested)
                {
                    await TryRunCloudBackupAsync(scope.ServiceProvider, db, allBackup?.FileName, cancellationToken);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Nightly rolling backup run encountered an unexpected error.");
            }
        }

        private async Task TryRunCloudBackupAsync(
            IServiceProvider serviceProvider,
            ApplicationDbContext db,
            string? allCompaniesLocalBackupFileName,
            CancellationToken cancellationToken)
        {
            try
            {
                var cloudConfig = await db.CloudBackupConfigs
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == 1, cancellationToken);

                if (cloudConfig == null || !cloudConfig.IsConnected || !cloudConfig.AutoBackupEnabled)
                {
                    return;
                }

                var cloudBackupService = serviceProvider.GetService<ICloudBackupService>();
                if (cloudBackupService == null)
                {
                    return;
                }

                var result = !string.IsNullOrWhiteSpace(allCompaniesLocalBackupFileName)
                    ? await cloudBackupService.UploadLocalBackupAsync(
                        allCompaniesLocalBackupFileName,
                        "Scheduled",
                        "NightlyScheduler",
                        cancellationToken)
                    : await cloudBackupService.RunBackupAsync(
                        "Scheduled",
                        "NightlyScheduler",
                        cancellationToken);

                _logger.LogInformation(
                    "Nightly encrypted cloud backup uploaded to Google Drive: {FileName} (DriveFileId={DriveFileId}).",
                    result.FileName,
                    result.DriveFileId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Nightly cloud backup upload failed after local rolling backup.");
            }
        }

        private async Task TryFlushPendingCloudUploadsAsync(CancellationToken cancellationToken)
        {
            if (_changeTracker == null || _changeTracker.GetPendingUploads().Count == 0)
            {
                return;
            }

            try
            {
                using var scope = _scopeFactory.CreateScope();
                InitializeSystemContext(scope.ServiceProvider, "StartupPendingUploader");
                var cloudService = scope.ServiceProvider.GetService<ICloudBackupService>();
                if (cloudService == null) return;

                int uploaded = await cloudService.ProcessPendingUploadsAsync("StartupPendingUploader", cancellationToken);
                if (uploaded > 0)
                {
                    _logger.LogInformation("Uploaded {Count} pending offline backup(s) to Google Drive.", uploaded);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Pending offline backup upload retry deferred.");
            }
        }

        private static void InitializeSystemContext(IServiceProvider services, string actorName)
        {
            var execCtx = services.GetService<IExecutionContext>();
            if (execCtx != null && !execCtx.IsAuthenticated)
            {
                execCtx.Initialize(null, null, ActorType.System, actorName, "SuperAdmin", true);
            }
        }

        private long? _lastObservedPgXactCommit;

        private async Task<bool> DetectDatabaseMutationAsync(ApplicationDbContext db, CancellationToken cancellationToken)
        {
            if (_changeTracker != null && _changeTracker.IsDirty)
            {
                return true;
            }

            try
            {
                if (!db.Database.IsRelational())
                {
                    return false;
                }
                var conn = db.Database.GetDbConnection();
                bool shouldClose = conn.State != System.Data.ConnectionState.Open;
                if (shouldClose) await conn.OpenAsync(cancellationToken);
                try
                {
                    await using var cmd = conn.CreateCommand();
                    cmd.CommandTimeout = 5;
                    cmd.CommandText = "SELECT xact_commit FROM pg_stat_database WHERE datname = current_database()";
                    var scalar = await cmd.ExecuteScalarAsync(cancellationToken);
                    if (scalar != null && long.TryParse(scalar.ToString(), out long commits))
                    {
                        bool changed = _lastObservedPgXactCommit.HasValue && commits > _lastObservedPgXactCommit.Value;
                        _lastObservedPgXactCommit = commits;
                        return changed;
                    }
                }
                finally
                {
                    if (shouldClose) await conn.CloseAsync();
                }
            }
            catch
            {
                // Non-PostgreSQL or transient error: fall back to ChangeTracker state.
            }

            return false;
        }

        private async Task TryRunPeriodicDirtyCloudBackupAsync(TimeSpan minInterval, CancellationToken cancellationToken)
        {
            if (_changeTracker == null)
            {
                return;
            }

            bool isDirty = _changeTracker.IsDirty;
            if (!isDirty)
            {
                using var probeScope = _scopeFactory.CreateScope();
                var probeDb = probeScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                isDirty = await DetectDatabaseMutationAsync(probeDb, cancellationToken);
                if (isDirty)
                {
                    _changeTracker.MarkDirty();
                }
            }

            if (!isDirty)
            {
                return;
            }

            DateTime nowUtc = DateTime.UtcNow;
            var lastCloud = _changeTracker.LastCloudBackupAtUtc;
            if (lastCloud.HasValue && (nowUtc - lastCloud.Value) < minInterval)
            {
                return;
            }

            if (_lastPeriodicAttemptUtc.HasValue)
            {
                int backoffMultiplier = Math.Min(4, 1 << Math.Min(_consecutivePeriodicFailures, 2));
                TimeSpan effectiveWait = TimeSpan.FromMinutes(Math.Min(60, minInterval.TotalMinutes * backoffMultiplier));
                if ((nowUtc - _lastPeriodicAttemptUtc.Value) < effectiveWait)
                {
                    return;
                }
            }

            _lastPeriodicAttemptUtc = nowUtc;

            try
            {
                using var scope = _scopeFactory.CreateScope();
                InitializeSystemContext(scope.ServiceProvider, "PeriodicScheduler");
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var cloudConfig = await db.CloudBackupConfigs
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == 1, cancellationToken);

                if (cloudConfig == null || !cloudConfig.IsConnected || !cloudConfig.AutoBackupEnabled)
                {
                    return;
                }

                var cloudService = scope.ServiceProvider.GetService<ICloudBackupService>();
                if (cloudService == null) return;

                var record = await cloudService.RunBackupAsync("PeriodicDirty", "PeriodicScheduler", cancellationToken);
                _consecutivePeriodicFailures = 0;
                _logger.LogInformation(
                    "Periodic dirty-check cloud backup uploaded: {FileName} (DriveFileId={DriveFileId}).",
                    record.FileName,
                    record.DriveFileId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _consecutivePeriodicFailures++;
                _logger.LogWarning(
                    ex,
                    "Periodic dirty-check cloud backup failed (attempt #{Failures}); backing off.",
                    _consecutivePeriodicFailures);
            }
        }
    }
}
