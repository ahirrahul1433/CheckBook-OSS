using CheckBook.Application.Administration.DTOs;
using CheckBook.Application.Administration.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.AI;
using CheckBook.Domain.Audit;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Administration.Services
{
    public partial class CompanyBackupService : ICompanyBackupService
    {
        public const string FormatVersion = "cbk-company-v1";
        public const long MaxArchiveBytes = 52_428_800L; // 50 MB
        private const long MaxManifestEntryBytes = 5L * 1024 * 1024;
        private const long MaxDataEntryBytes = 100L * 1024 * 1024;

        private readonly ApplicationDbContext _context;
        private readonly IExecutionContext _executionContext;
        private readonly IAuthValidationCache? _authValidationCache;
        private readonly ILogger<CompanyBackupService> _logger;
        private readonly JsonSerializerOptions _portableJsonOptions;

        public CompanyBackupService(
            ApplicationDbContext context,
            IExecutionContext executionContext,
            IAuthValidationCache? authValidationCache = null,
            ILogger<CompanyBackupService>? logger = null)
        {
            _context = context;
            _executionContext = executionContext;
            _authValidationCache = authValidationCache;
            _logger = logger ?? NullLogger<CompanyBackupService>.Instance;
            _portableJsonOptions = BuildPortableJsonOptions(context.Model);
        }

        public async Task<(byte[] ZipBytes, string FileName)> ExportCompanyZipAsync(
            int companyId,
            CancellationToken ct = default)
        {
            if (companyId <= 0)
            {
                throw new BusinessException("A valid companyId is required.", "INVALID_COMPANY_ID", 400);
            }

            var company = await _context.Companies
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == companyId && c.IsActive, ct);

            if (company == null)
            {
                throw new BusinessException($"Company #{companyId} was not found.", "COMPANY_NOT_FOUND", 404);
            }

            var payload = await LoadCompanyPayloadAsync(company, ct);
            var tableCounts = BuildTableCounts(payload);

            byte[] dataBytes = JsonSerializer.SerializeToUtf8Bytes(payload, _portableJsonOptions);
            string dataSha256 = Convert.ToHexStringLower(SHA256.HashData(dataBytes));

            DateTime exportedAtUtc = DateTime.UtcNow;
            var manifest = new CompanyBackupManifestDto
            {
                FormatVersion = FormatVersion,
                ExportedAtUtc = exportedAtUtc,
                SourceCompanyId = company.Id,
                CompanyName = company.CompanyName,
                Gstin = company.GSTNo,
                TableCounts = tableCounts,
                DataSha256 = dataSha256
            };

            byte[] manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, _portableJsonOptions);

            byte[] zipBytes;
            using (var ms = new MemoryStream())
            {
                using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
                {
                    await WriteEntryAsync(archive, "manifest.json", manifestBytes, ct);
                    await WriteEntryAsync(archive, "data.json", dataBytes, ct);
                }
                zipBytes = ms.ToArray();
            }

            DateTime istNow = TimeZoneInfo.ConvertTimeFromUtc(
                exportedAtUtc,
                DatabaseBackupService.ResolveIstTimeZone());
            string sanitizedName = SanitizeArchiveFileNameSegment(company.CompanyName, $"Company_{company.Id}");
            string fileName = $"{sanitizedName}_Backup_{istNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}.zip";

            await RecordAuditLogAsync(
                company.Id,
                "Export Company Backup",
                new
                {
                    FileName = fileName,
                    company.Id,
                    company.CompanyName,
                    DataSha256 = dataSha256,
                    TotalRecords = tableCounts.Values.Sum()
                },
                ct);

            return (zipBytes, fileName);
        }

        public async Task<CompanyRestoreResultDto> RestoreCompanyZipAsync(
            Stream zipStream,
            CompanyRestoreMode mode,
            int? targetCompanyId,
            string? overrideCompanyName,
            CancellationToken ct = default)
        {
            if (zipStream == null)
            {
                throw new BusinessException("Backup archive stream is required.", "INVALID_BACKUP_ARCHIVE", 400);
            }

            if (!Enum.IsDefined(mode))
            {
                throw new BusinessException("Invalid company restore mode.", "INVALID_RESTORE_MODE", 400);
            }

            byte[] archiveBytes = await ReadArchiveBytesBoundedAsync(zipStream, ct);
            var (manifest, payload) = await ParseAndVerifyArchiveAsync(archiveBytes, ct);

            // Never carry encrypted AI keys across environments/companies.
            foreach (var aiSetting in payload.CompanyAiSettings)
            {
                aiSetting.EncryptedApiKey = null;
            }

            if (mode == CompanyRestoreMode.OverwriteExisting)
            {
                if (!targetCompanyId.HasValue || targetCompanyId.Value <= 0)
                {
                    throw new BusinessException(
                        "targetCompanyId is required when restoring in OverwriteExisting mode.",
                        "TARGET_COMPANY_REQUIRED",
                        400);
                }

                bool targetExists = await _context.Companies
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .AnyAsync(c => c.Id == targetCompanyId.Value && c.IsActive, ct);

                if (!targetExists)
                {
                    throw new BusinessException(
                        $"Target company #{targetCompanyId.Value} was not found.",
                        "COMPANY_NOT_FOUND",
                        404);
                }
            }

            var strategy = _context.Database.CreateExecutionStrategy();
            CompanyRestoreResultDto result = await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = _context.Database.IsRelational() && _context.Database.CurrentTransaction == null
                    ? await _context.Database.BeginTransactionAsync(ct)
                    : null;

                try
                {
                    CompanyRestoreResultDto restoreResult = mode == CompanyRestoreMode.RestoreAsNew
                        ? await ExecuteRestoreAsNewAsync(payload, overrideCompanyName, ct)
                        : await ExecuteOverwriteExistingAsync(targetCompanyId!.Value, payload, overrideCompanyName, ct);

                    if (transaction != null)
                    {
                        await transaction.CommitAsync(ct);
                    }

                    return restoreResult;
                }
                catch
                {
                    if (transaction != null)
                    {
                        await transaction.RollbackAsync(CancellationToken.None);
                    }
                    throw;
                }
            });

            _authValidationCache?.EvictCompany(result.CompanyId);

            await RecordAuditLogAsync(
                result.CompanyId,
                "Restore Company Backup",
                new
                {
                    SourceCompanyId = manifest.SourceCompanyId,
                    SourceCompanyName = manifest.CompanyName,
                    TargetCompanyId = result.CompanyId,
                    TargetCompanyName = result.CompanyName,
                    Mode = mode.ToString(),
                    result.TotalRecordsRestored,
                    manifest.DataSha256
                },
                ct);

            return result;
        }

        private async Task<CompanyBackupDataPayload> LoadCompanyPayloadAsync(Company company, CancellationToken ct)
        {
            int cid = company.Id;

            var payload = new CompanyBackupDataPayload
            {
                Company = company,
                FinancialYears = await _context.FinancialYears.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                AccountGroups = await _context.AccountGroups.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                Accounts = await _context.Accounts.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                Parties = await _context.Parties.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                Warehouses = await _context.Warehouses.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                ProductCategories = await _context.ProductCategories.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                ProductGroups = await _context.ProductGroups.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                Products = await _context.Products.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                PartyPriceLists = await _context.PartyPriceLists.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                DocumentSequences = await _context.DocumentSequences.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                GstPeriods = await _context.GstPeriods.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                FixedAssets = await _context.FixedAssets.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                PosShifts = await _context.PosShifts.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                CompanyAiSettings = await _context.CompanyAiSettings.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                RecurringInvoices = await _context.RecurringInvoices.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                Journals = await _context.Journals.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                JournalLines = await _context.JournalLines.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                Invoices = await _context.Invoices.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                InvoiceItems = await _context.InvoiceItems.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                InvoiceCharges = await _context.InvoiceCharges.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                StockAdjustments = await _context.StockAdjustments.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                StockAdjustmentLines = await _context.StockAdjustmentLines.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                StockTransfers = await _context.StockTransfers.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                StockTransferLines = await _context.StockTransferLines.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                InventoryLayers = await _context.InventoryLayers.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                FIFOAllocations = await _context.FIFOAllocations.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                TradeOrders = await _context.TradeOrders.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                TradeOrderItems = await _context.TradeOrderItems.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                AiDraftSuggestions = await _context.AiDraftSuggestions.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                ApprovalRequests = await _context.ApprovalRequests.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct),
                DocumentAttachments = await _context.DocumentAttachments.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.CompanyId == cid).OrderBy(x => x.Id).ToListAsync(ct)
            };

            foreach (var aiSetting in payload.CompanyAiSettings)
            {
                aiSetting.EncryptedApiKey = null;
            }

            return payload;
        }

        private static Dictionary<string, int> BuildTableCounts(CompanyBackupDataPayload p) => new()
        {
            ["Companies"] = p.Company != null ? 1 : 0,
            ["FinancialYears"] = p.FinancialYears.Count,
            ["AccountGroups"] = p.AccountGroups.Count,
            ["Accounts"] = p.Accounts.Count,
            ["Parties"] = p.Parties.Count,
            ["Warehouses"] = p.Warehouses.Count,
            ["ProductCategories"] = p.ProductCategories.Count,
            ["ProductGroups"] = p.ProductGroups.Count,
            ["Products"] = p.Products.Count,
            ["PartyPriceLists"] = p.PartyPriceLists.Count,
            ["DocumentSequences"] = p.DocumentSequences.Count,
            ["GstPeriods"] = p.GstPeriods.Count,
            ["FixedAssets"] = p.FixedAssets.Count,
            ["PosShifts"] = p.PosShifts.Count,
            ["CompanyAiSettings"] = p.CompanyAiSettings.Count,
            ["RecurringInvoices"] = p.RecurringInvoices.Count,
            ["Journals"] = p.Journals.Count,
            ["JournalLines"] = p.JournalLines.Count,
            ["Invoices"] = p.Invoices.Count,
            ["InvoiceItems"] = p.InvoiceItems.Count,
            ["InvoiceCharges"] = p.InvoiceCharges.Count,
            ["StockAdjustments"] = p.StockAdjustments.Count,
            ["StockAdjustmentLines"] = p.StockAdjustmentLines.Count,
            ["StockTransfers"] = p.StockTransfers.Count,
            ["StockTransferLines"] = p.StockTransferLines.Count,
            ["InventoryLayers"] = p.InventoryLayers.Count,
            ["FIFOAllocations"] = p.FIFOAllocations.Count,
            ["TradeOrders"] = p.TradeOrders.Count,
            ["TradeOrderItems"] = p.TradeOrderItems.Count,
            ["AiDraftSuggestions"] = p.AiDraftSuggestions.Count,
            ["ApprovalRequests"] = p.ApprovalRequests.Count,
            ["DocumentAttachments"] = p.DocumentAttachments.Count
        };

        private static JsonSerializerOptions BuildPortableJsonOptions(IModel efModel)
        {
            var resolver = new DefaultJsonTypeInfoResolver();
            resolver.Modifiers.Add(typeInfo =>
            {
                var efType = efModel.FindEntityType(typeInfo.Type);
                if (efType == null) return;

                var navNames = efType.GetNavigations()
                    .Select(n => n.Name)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (var prop in typeInfo.Properties)
                {
                    if (navNames.Contains(prop.Name))
                    {
                        prop.ShouldSerialize = (_, _) => false;
                        prop.Set = null;
                    }
                    else if (typeInfo.Type == typeof(CompanyAiSetting) &&
                             string.Equals(prop.Name, nameof(CompanyAiSetting.EncryptedApiKey), StringComparison.OrdinalIgnoreCase))
                    {
                        prop.ShouldSerialize = (_, _) => false;
                        prop.Set = null;
                    }
                    else if (typeInfo.Type == typeof(DocumentSequence) &&
                             string.Equals(prop.Name, nameof(DocumentSequence.RowVersion), StringComparison.OrdinalIgnoreCase))
                    {
                        prop.ShouldSerialize = (_, _) => false;
                        prop.Set = null;
                    }
                }
            });

            var options = new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
                WriteIndented = false,
                TypeInfoResolver = resolver
            };
            options.Converters.Add(new UtcDateTimeConverter());
            options.Converters.Add(new NullableUtcDateTimeConverter());
            return options;
        }

        private async Task RecordAuditLogAsync(int companyId, string action, object details, CancellationToken ct)
        {
            try
            {
                string actor = string.IsNullOrWhiteSpace(_executionContext.Username)
                    ? "System"
                    : _executionContext.Username;
                string actorId = _executionContext.ActorId?.ToString() ?? actor;

                _context.AuditLogs.Add(new AuditLog
                {
                    CompanyId = companyId,
                    Username = actor,
                    ActorId = actorId,
                    ActorType = _executionContext.Type,
                    Action = action,
                    EntityType = "CompanyBackup",
                    EntityId = companyId,
                    NewValues = JsonSerializer.Serialize(details),
                    Timestamp = DateTime.UtcNow
                });
                await _context.SaveChangesAsync(ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to write audit log for {Action} on company {CompanyId}.", action, companyId);
            }
        }

        private sealed class UtcDateTimeConverter : JsonConverter<DateTime>
        {
            public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                var dt = reader.GetDateTime();
                return dt.Kind == DateTimeKind.Unspecified
                    ? DateTime.SpecifyKind(dt, DateTimeKind.Utc)
                    : dt.ToUniversalTime();
            }

            public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
            {
                var utc = value.Kind == DateTimeKind.Unspecified
                    ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
                    : value.ToUniversalTime();
                writer.WriteStringValue(utc);
            }
        }

        private sealed class NullableUtcDateTimeConverter : JsonConverter<DateTime?>
        {
            public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.Null) return null;
                var dt = reader.GetDateTime();
                return dt.Kind == DateTimeKind.Unspecified
                    ? DateTime.SpecifyKind(dt, DateTimeKind.Utc)
                    : dt.ToUniversalTime();
            }

            public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options)
            {
                if (!value.HasValue)
                {
                    writer.WriteNullValue();
                    return;
                }
                var utc = value.Value.Kind == DateTimeKind.Unspecified
                    ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc)
                    : value.Value.ToUniversalTime();
                writer.WriteStringValue(utc);
            }
        }

        internal sealed class CompanyBackupDataPayload
        {
            public Company? Company { get; set; }
            public List<FinancialYear> FinancialYears { get; set; } = new();
            public List<AccountGroup> AccountGroups { get; set; } = new();
            public List<Account> Accounts { get; set; } = new();
            public List<Party> Parties { get; set; } = new();
            public List<Warehouse> Warehouses { get; set; } = new();
            public List<ProductCategory> ProductCategories { get; set; } = new();
            public List<ProductGroup> ProductGroups { get; set; } = new();
            public List<Product> Products { get; set; } = new();
            public List<PartyPriceList> PartyPriceLists { get; set; } = new();
            public List<DocumentSequence> DocumentSequences { get; set; } = new();
            public List<GstPeriod> GstPeriods { get; set; } = new();
            public List<FixedAsset> FixedAssets { get; set; } = new();
            public List<PosShift> PosShifts { get; set; } = new();
            public List<CompanyAiSetting> CompanyAiSettings { get; set; } = new();
            public List<RecurringInvoice> RecurringInvoices { get; set; } = new();
            public List<Journal> Journals { get; set; } = new();
            public List<JournalLine> JournalLines { get; set; } = new();
            public List<Invoice> Invoices { get; set; } = new();
            public List<InvoiceItem> InvoiceItems { get; set; } = new();
            public List<InvoiceCharge> InvoiceCharges { get; set; } = new();
            public List<StockAdjustment> StockAdjustments { get; set; } = new();
            public List<StockAdjustmentLine> StockAdjustmentLines { get; set; } = new();
            public List<StockTransfer> StockTransfers { get; set; } = new();
            public List<StockTransferLine> StockTransferLines { get; set; } = new();
            public List<InventoryLayer> InventoryLayers { get; set; } = new();
            public List<FIFOAllocation> FIFOAllocations { get; set; } = new();
            public List<TradeOrder> TradeOrders { get; set; } = new();
            public List<TradeOrderItem> TradeOrderItems { get; set; } = new();
            public List<AiDraftSuggestion> AiDraftSuggestions { get; set; } = new();
            public List<ApprovalRequest> ApprovalRequests { get; set; } = new();
            public List<DocumentAttachment> DocumentAttachments { get; set; } = new();
        }
    }
}
