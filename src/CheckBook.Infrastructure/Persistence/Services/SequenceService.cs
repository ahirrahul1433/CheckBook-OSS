using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Audit;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Persistence.Services
{
    public class SequenceService(ApplicationDbContext dbContext) : ISequenceService, INumberingSettingsService
    {
        private readonly ApplicationDbContext _dbContext = dbContext;

        private static readonly Regex SafeCodeRegex = new(@"^[A-Za-z0-9/_-]+$", RegexOptions.Compiled);

        private sealed record SeriesDefinition(
            string CanonicalType,
            string DisplayLabel,
            string DefaultPrefix,
            bool DefaultIncludeFy);

        private static readonly SeriesDefinition[] DefinedSeries =
        [
            new(DocumentTypes.Sales, "Sales Invoice", "SAL", true),
            new(DocumentTypes.Purchase, "Purchase Invoice", "PUR", true),
            new(DocumentTypes.SalesReturn, "Sales Return / Credit Note", "CN", true),
            new(DocumentTypes.PurchaseReturn, "Purchase Return / Debit Note", "DN", true),
            new(DocumentTypes.Payment, "Payment Voucher", "PAY", true),
            new(DocumentTypes.Receipt, "Receipt Voucher", "REC", true),
            new(DocumentTypes.Contra, "Contra Voucher", "CON", true),
            new(DocumentTypes.Journal, "Journal Voucher", "JV", true),
            new(DocumentTypes.ProductCode, "Product Code", "PRD", false),
            new(DocumentTypes.AccountCode, "Account Code", "ACC", false),
        ];

        public static string CanonicalizeDocumentType(string documentType)
        {
            var raw = (documentType ?? string.Empty).Trim();
            return raw.ToLowerInvariant() switch
            {
                "sales" or "sales invoice" or "inv" or "sal" => DocumentTypes.Sales,
                "purchase" or "purchase invoice" or "pur" => DocumentTypes.Purchase,
                "salesreturn" or "sales return" or "srn" or "creditnote" or "credit note" or "cn" => DocumentTypes.SalesReturn,
                "purchasereturn" or "purchase return" or "prn" or "debitnote" or "debit note" or "dn" => DocumentTypes.PurchaseReturn,
                "payment" or "payment voucher" or "pv" or "pay" => DocumentTypes.Payment,
                "receipt" or "receipt voucher" or "rv" or "rec" => DocumentTypes.Receipt,
                "contra" or "contra voucher" or "cv" or "con" => DocumentTypes.Contra,
                "journal" or "journal voucher" or "jv" => DocumentTypes.Journal,
                "product" or "product code" or "prd" => DocumentTypes.ProductCode,
                "account" or "account code" or "acc" => DocumentTypes.AccountCode,
                _ => raw
            };
        }

        private static SeriesDefinition GetDefinition(string documentType)
        {
            var canonical = CanonicalizeDocumentType(documentType);
            var matched = DefinedSeries.FirstOrDefault(s =>
                string.Equals(s.CanonicalType, canonical, StringComparison.OrdinalIgnoreCase));
            if (matched != null) return matched;

            var fallbackPrefix = canonical.Length > 0
                ? canonical.Substring(0, Math.Min(3, canonical.Length)).ToUpperInvariant()
                : "DOC";
            return new SeriesDefinition(canonical, canonical, fallbackPrefix, true);
        }

        private static string GetFyShortName(string yearName)
        {
            if (string.IsNullOrWhiteSpace(yearName)) return "XX-XX";
            var parts = yearName.Split('-');
            if (parts.Length == 2 && parts[0].Length == 4)
            {
                return $"{parts[0].Substring(2)}-{parts[1]}";
            }
            return yearName;
        }

        public static string FormatDocumentNumber(
            string prefix,
            string separator,
            bool includeFinancialYear,
            int paddingLength,
            string fyYearName,
            long seqNumber)
        {
            var safePrefix = string.IsNullOrWhiteSpace(prefix) ? "DOC" : prefix.Trim().ToUpperInvariant();
            var safeSep = separator == "-" ? "-" : "/";
            var pad = Math.Clamp(paddingLength, 2, 8);
            var numStr = seqNumber.ToString().PadLeft(pad, '0');

            if (includeFinancialYear)
            {
                var fyShort = GetFyShortName(fyYearName);
                return $"{safePrefix}{safeSep}{fyShort}{safeSep}{numStr}";
            }

            return $"{safePrefix}{safeSep}{numStr}";
        }

        public async Task<string> GetNextDocumentNumberAsync(
            int companyId,
            int financialYearId,
            string documentType,
            string fyShortName = "")
        {
            var def = GetDefinition(documentType);
            long lastNumber;
            string prefix = def.DefaultPrefix;
            string separator = "/";
            bool includeFy = def.DefaultIncludeFy;
            int paddingLength = 4;

            if (_dbContext.Database.IsNpgsql())
            {
                const string sql = @"
INSERT INTO ""DocumentSequences""
    (""CompanyId"", ""FinancialYearId"", ""DocumentType"", ""LastNumber"", ""Prefix"", ""Separator"", ""IncludeFinancialYear"", ""PaddingLength"", ""StartingNumber"")
VALUES (@p0, @p1, @p2, 1, @p3, @p4, @p5, @p6, 1)
ON CONFLICT (""CompanyId"", ""FinancialYearId"", ""DocumentType"")
DO UPDATE SET ""LastNumber"" = CASE
    WHEN ""DocumentSequences"".""LastNumber"" + 1 < ""DocumentSequences"".""StartingNumber""
        THEN ""DocumentSequences"".""StartingNumber""
    ELSE ""DocumentSequences"".""LastNumber"" + 1
END
RETURNING ""LastNumber"", ""Prefix"", ""Separator"", ""IncludeFinancialYear"", ""PaddingLength"";";

                var connection = _dbContext.Database.GetDbConnection();
                if (connection.State != System.Data.ConnectionState.Open)
                    await connection.OpenAsync();

                using var cmd = connection.CreateCommand();
                cmd.CommandText = sql;
                cmd.Transaction = _dbContext.Database.CurrentTransaction?.GetDbTransaction();

                void AddParam(string name, object? val)
                {
                    var p = cmd.CreateParameter();
                    p.ParameterName = name;
                    p.Value = val ?? DBNull.Value;
                    cmd.Parameters.Add(p);
                }

                AddParam("@p0", companyId);
                AddParam("@p1", financialYearId);
                AddParam("@p2", def.CanonicalType);
                AddParam("@p3", def.DefaultPrefix);
                AddParam("@p4", "/");
                AddParam("@p5", def.DefaultIncludeFy);
                AddParam("@p6", 4);

                using var reader = await cmd.ExecuteReaderAsync();
                if (!await reader.ReadAsync())
                    throw new InvalidOperationException("Failed to acquire next document sequence number.");

                lastNumber = reader.GetInt64(0);
                if (!reader.IsDBNull(1) && !string.IsNullOrWhiteSpace(reader.GetString(1)))
                    prefix = reader.GetString(1);
                if (!reader.IsDBNull(2) && !string.IsNullOrWhiteSpace(reader.GetString(2)))
                    separator = reader.GetString(2);
                includeFy = reader.GetBoolean(3);
                paddingLength = reader.GetInt32(4);
            }
            else
            {
                // Fallback for InMemory / SQLite unit test providers
                var seq = await _dbContext.DocumentSequences.FirstOrDefaultAsync(d =>
                    d.CompanyId == companyId &&
                    d.FinancialYearId == financialYearId &&
                    d.DocumentType == def.CanonicalType);

                if (seq == null)
                {
                    seq = new DocumentSequence
                    {
                        CompanyId = companyId,
                        FinancialYearId = financialYearId,
                        DocumentType = def.CanonicalType,
                        Prefix = def.DefaultPrefix,
                        Separator = "/",
                        IncludeFinancialYear = def.DefaultIncludeFy,
                        PaddingLength = 4,
                        StartingNumber = 1,
                        LastNumber = 1
                    };
                    _dbContext.DocumentSequences.Add(seq);
                }
                else
                {
                    seq.LastNumber = Math.Max(seq.LastNumber + 1, Math.Max(1, seq.StartingNumber));
                    if (!string.IsNullOrWhiteSpace(seq.Prefix)) prefix = seq.Prefix!;
                    separator = seq.Separator;
                    includeFy = seq.IncludeFinancialYear;
                    paddingLength = seq.PaddingLength;
                }

                await _dbContext.SaveChangesAsync();
                lastNumber = seq.LastNumber;
            }

            if (includeFy && string.IsNullOrEmpty(fyShortName))
            {
                var fy = await _dbContext.FinancialYears.AsNoTracking()
                    .FirstOrDefaultAsync(f => f.Id == financialYearId);
                fyShortName = fy?.YearName ?? "XX-XX";
            }

            return FormatDocumentNumber(prefix, separator, includeFy, paddingLength, fyShortName, lastNumber);
        }

        private async Task<FinancialYear> ResolveTargetFinancialYearAsync(int companyId, int? financialYearId)
        {
            FinancialYear? fy = null;
            if (financialYearId.HasValue && financialYearId.Value > 0)
            {
                fy = await _dbContext.FinancialYears.AsNoTracking()
                    .FirstOrDefaultAsync(f => f.CompanyId == companyId && f.Id == financialYearId.Value);
            }
            fy ??= await _dbContext.FinancialYears.AsNoTracking()
                .Where(f => f.CompanyId == companyId)
                .OrderByDescending(f => f.IsCurrent)
                .ThenByDescending(f => f.StartDate)
                .FirstOrDefaultAsync();

            if (fy == null)
                throw new BusinessException("No Financial Year found for this company.");
            return fy;
        }

        private static NumberingSeriesDto MapToSeriesDto(
            SeriesDefinition def,
            DocumentSequence? row,
            FinancialYear fy)
        {
            var prefix = !string.IsNullOrWhiteSpace(row?.Prefix) ? row!.Prefix! : def.DefaultPrefix;
            var sep = row?.Separator == "-" ? "-" : "/";
            var includeFy = row?.IncludeFinancialYear ?? def.DefaultIncludeFy;
            var padLen = row != null ? Math.Clamp(row.PaddingLength, 2, 8) : 4;
            var startNo = row != null ? Math.Max(1L, row.StartingNumber) : 1L;
            var lastNo = row?.LastNumber ?? 0L;
            var nextSeq = Math.Max(lastNo + 1, startNo);

            return new NumberingSeriesDto
            {
                DocumentType = def.CanonicalType,
                DisplayLabel = def.DisplayLabel,
                DefaultPrefix = def.DefaultPrefix,
                Prefix = prefix,
                Separator = sep,
                IncludeFinancialYear = includeFy,
                PaddingLength = padLen,
                StartingNumber = startNo,
                LastNumber = lastNo,
                NextSequenceNumber = nextSeq,
                FormattedPreview = FormatDocumentNumber(prefix, sep, includeFy, padLen, fy.YearName, nextSeq),
                FinancialYearId = fy.Id,
                FinancialYearName = fy.YearName
            };
        }

        public async Task<IReadOnlyList<NumberingSeriesDto>> GetAllSeriesAsync(int companyId, int? financialYearId = null)
        {
            var fy = await ResolveTargetFinancialYearAsync(companyId, financialYearId);
            var rows = await _dbContext.DocumentSequences
                .AsNoTracking()
                .Where(d => d.CompanyId == companyId && d.FinancialYearId == fy.Id)
                .ToListAsync();

            return DefinedSeries
                .Select(def =>
                {
                    var row = rows.FirstOrDefault(r =>
                        string.Equals(r.DocumentType, def.CanonicalType, StringComparison.OrdinalIgnoreCase));
                    return MapToSeriesDto(def, row, fy);
                })
                .ToList();
        }

        public async Task<NumberingSeriesDto> UpdateSeriesAsync(
            int companyId,
            int? financialYearId,
            string documentType,
            NumberingSeriesUpdateDto dto,
            string username)
        {
            var def = GetDefinition(documentType);
            if (!DefinedSeries.Any(d => string.Equals(d.CanonicalType, def.CanonicalType, StringComparison.OrdinalIgnoreCase)))
                throw new ValidationException($"Unsupported numbering documentType '{documentType}'.");

            var prefix = (dto.Prefix ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(prefix) || prefix.Length > 20 || !SafeCodeRegex.IsMatch(prefix))
                throw new ValidationException("Prefix must be 1-20 characters using letters, numbers, '-' or '_'.");

            var separator = (dto.Separator ?? "/").Trim();
            if (separator != "/" && separator != "-")
                throw new ValidationException("Separator must be '/' or '-'.");

            if (dto.PaddingLength < 2 || dto.PaddingLength > 8)
                throw new ValidationException("PaddingLength must be between 2 and 8 digits.");

            if (dto.StartingNumber < 1)
                throw new ValidationException("StartingNumber must be at least 1.");

            var fy = await ResolveTargetFinancialYearAsync(companyId, financialYearId);

            var seq = await _dbContext.DocumentSequences.FirstOrDefaultAsync(d =>
                d.CompanyId == companyId &&
                d.FinancialYearId == fy.Id &&
                d.DocumentType == def.CanonicalType);

            if (seq != null)
            {
                await _dbContext.Entry(seq).ReloadAsync();
            }

            object? beforeState = null;
            if (seq == null)
            {
                seq = new DocumentSequence
                {
                    CompanyId = companyId,
                    FinancialYearId = fy.Id,
                    DocumentType = def.CanonicalType,
                    LastNumber = 0,
                    Prefix = prefix,
                    Separator = separator,
                    IncludeFinancialYear = dto.IncludeFinancialYear,
                    PaddingLength = dto.PaddingLength,
                    StartingNumber = dto.StartingNumber
                };
                _dbContext.DocumentSequences.Add(seq);
            }
            else
            {
                beforeState = new
                {
                    seq.DocumentType,
                    seq.Prefix,
                    seq.Separator,
                    seq.IncludeFinancialYear,
                    seq.PaddingLength,
                    seq.StartingNumber,
                    seq.LastNumber
                };

                seq.Prefix = prefix;
                seq.Separator = separator;
                seq.IncludeFinancialYear = dto.IncludeFinancialYear;
                seq.PaddingLength = dto.PaddingLength;
                seq.StartingNumber = dto.StartingNumber;
            }

            await _dbContext.SaveChangesAsync();

            var afterState = new
            {
                seq.DocumentType,
                seq.Prefix,
                seq.Separator,
                seq.IncludeFinancialYear,
                seq.PaddingLength,
                seq.StartingNumber,
                seq.LastNumber
            };

            _dbContext.AuditLogs.Add(new AuditLog
            {
                CompanyId = companyId,
                Username = string.IsNullOrWhiteSpace(username) ? "System" : username,
                ActorId = username ?? "System",
                ActorType = ActorType.User,
                Action = "NumberingConfigUpdated",
                EntityType = "DocumentSequence",
                EntityId = seq.Id,
                OldValues = beforeState != null ? JsonSerializer.Serialize(beforeState) : null,
                NewValues = JsonSerializer.Serialize(afterState),
                Timestamp = DateTime.UtcNow
            });
            await _dbContext.SaveChangesAsync();

            return MapToSeriesDto(def, seq, fy);
        }

        public async Task<IReadOnlyList<NumberingHistoryDto>> GetNumberingHistoryAsync(int companyId, int limit = 50)
        {
            var clamped = Math.Clamp(limit, 1, 200);
            return await _dbContext.AuditLogs
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId &&
                            (a.EntityType == "DocumentSequence" ||
                             a.Action == "NumberingConfigUpdated" ||
                             a.Action == "InvoiceRenumbered" ||
                             a.Action == "VoucherRenumbered" ||
                             a.Action == "RenumberDocument"))
                .OrderByDescending(a => a.Timestamp)
                .ThenByDescending(a => a.Id)
                .Take(clamped)
                .Select(a => new NumberingHistoryDto
                {
                    Id = a.Id,
                    Timestamp = a.Timestamp,
                    Username = a.Username,
                    Action = a.Action,
                    EntityType = a.EntityType,
                    EntityId = a.EntityId,
                    OldValues = a.OldValues,
                    NewValues = a.NewValues
                })
                .ToListAsync();
        }
    }
}
