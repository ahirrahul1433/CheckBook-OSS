using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Audit;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Masters;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Persistence;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace CheckBook.Infrastructure.Masters.Services
{
    /// <summary>
    /// Parses, validates, previews, and atomically commits bulk accounting vouchers
    /// (Contra, Receipt, Payment, Journal) from Excel (.xlsx) or CSV files.
    /// </summary>
    public class VoucherBulkImportService(
        ApplicationDbContext context,
        IVoucherService voucherService) : IVoucherBulkImportService
    {
        private readonly ApplicationDbContext _context = context;
        private readonly IVoucherService _voucherService = voucherService;

        private static readonly Regex MultiSpaceRegex = new(@"\s{2,}", RegexOptions.Compiled);

        private static readonly string[] SupportedDateFormats =
        {
            "yyyy-MM-dd", "yyyy/MM/dd",
            "dd/MM/yyyy", "d/M/yyyy", "dd/M/yyyy", "d/MM/yyyy",
            "dd-MM-yyyy", "d-M-yyyy", "dd-M-yyyy", "d-MM-yyyy",
            "dd MMM yyyy", "d MMM yyyy", "dd-MMM-yyyy", "d-MMM-yyyy",
            "dd MMMM yyyy", "d MMMM yyyy", "dd-MMM-yy", "d-MMM-yy"
        };

        private static readonly HashSet<string> VoucherHeaderTokens = new(StringComparer.OrdinalIgnoreCase)
        {
            "date", "voucherdate", "txdate", "txndate", "entrydate",
            "vouchertype", "type", "vchtype",
            "fromaccountcredit", "creditaccount", "fromaccount", "creditledger", "fromledger", "craccount", "paidfrom", "sourceaccount",
            "toaccountdebit", "debitaccount", "toaccount", "debitledger", "toledger", "draccount", "paidto", "destinationaccount",
            "amount", "amountrs", "amountinr", "amt", "value",
            "utrrefno", "utrno", "utr", "refno", "ref", "reference", "referenceno", "instrumentno", "chequeno", "chqno", "transactionid", "txnid",
            "instrumenttype", "paymentmode", "mode", "channel",
            "narration", "remarks", "description", "particulars", "notes"
        };

        private static readonly HashSet<string> TotalLabels = new(StringComparer.OrdinalIgnoreCase)
        {
            "total", "grand total", "sub total", "subtotal", "total amount", "net total", "closing total"
        };

        private sealed record AccountMeta(int Id, string Name, string AccountGroup, string AccountCode);

        private sealed record AccountLookup(
            Dictionary<int, AccountMeta> ActiveAccountsById,
            Dictionary<string, (int Id, string Name)> ByName,
            Dictionary<string, (int Id, string Name)> ByAlnum);

        private sealed record ExistingJournalRef(
            string VoucherType,
            string? InstrumentNo);

        public async Task<VoucherBulkParseResponseDto> ParseAsync(
            int companyId,
            byte[] fileBytes,
            string fileName,
            string contentType,
            CancellationToken ct = default,
            int? financialYearId = null)
        {
            if (fileBytes == null || fileBytes.Length == 0)
                throw new BusinessException("Import file is required.");
            if (fileBytes.Length > BulkImportService.MaxFileSizeBytes)
                throw new BusinessException("Import file exceeds maximum size of 15 MB.");

            var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
            string detectedFormat;
            List<List<string>> rawRows;

            if (ext == ".csv" || contentType.Contains("csv", StringComparison.OrdinalIgnoreCase))
            {
                detectedFormat = "CSV";
                rawRows = ReadCsvRows(fileBytes);
            }
            else if (ext == ".xlsx" || contentType.Contains("spreadsheetml", StringComparison.OrdinalIgnoreCase))
            {
                detectedFormat = "Excel";
                rawRows = ReadXlsxRows(fileBytes);
            }
            else if (ext == ".xls")
            {
                if (fileBytes.Length >= 4 &&
                    fileBytes[0] == 0x50 && fileBytes[1] == 0x4B &&
                    fileBytes[2] == 0x03 && fileBytes[3] == 0x04)
                {
                    detectedFormat = "Excel";
                    rawRows = ReadXlsxRows(fileBytes);
                }
                else
                {
                    throw new BusinessException("Legacy binary .xls format is not supported. Please save as .xlsx or .csv.");
                }
            }
            else
            {
                throw new BusinessException($"Unsupported file format '{ext}'. Supported: .xlsx, .csv.");
            }

            var rows = ParseTabularRows(rawRows);
            var fileHash = Convert.ToHexString(SHA256.HashData(fileBytes)).ToLowerInvariant();

            var response = new VoucherBulkParseResponseDto
            {
                DetectedFormat = detectedFormat,
                FileHash = fileHash,
                Rows = rows
            };

            if (rows.Count == 0)
            {
                response.Warnings.Add("No voucher rows were detected in the uploaded file.");
                return response;
            }

            await EnrichAndValidateAsync(companyId, rows, response.Warnings, financialYearId, ct);

            response.TotalRows = rows.Count;
            response.ErrorRows = rows.Count(r => !string.IsNullOrWhiteSpace(r.ValidationError));
            response.DuplicateRows = rows.Count(r => r.IsDuplicate);
            response.ValidRows = rows.Count(r => string.IsNullOrWhiteSpace(r.ValidationError) && !r.IsDuplicate);
            response.TotalAmount = rows.Where(r => r.Amount > 0m).Sum(r => r.Amount);
            return response;
        }

        public async Task<VoucherBulkCommitResponseDto> CommitAsync(
            int companyId,
            string username,
            VoucherBulkCommitRequestDto request,
            CancellationToken ct = default)
        {
            var response = new VoucherBulkCommitResponseDto();

            if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
            {
                var idemKey = request.IdempotencyKey.Trim();
                var existingBatch = await _context.ImportBatches
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(b => b.CompanyId == companyId && b.IdempotencyKey == idemKey && b.Status == "Committed", ct);

                if (existingBatch != null)
                {
                    response.ImportBatchId = existingBatch.Id;
                    response.ImportedCount = existingBatch.ImportedCount;
                    response.SkippedCount = existingBatch.SkippedCount;
                    response.ErrorCount = existingBatch.ErrorCount;
                    return response;
                }
            }

            if (request.Rows == null || request.Rows.Count == 0)
                return response;

            var lookup = await BuildAccountLookupAsync(companyId, ct);
            var openFys = await LoadOpenFinancialYearsAsync(companyId, request.FinancialYearId, ct);
            var existingRefs = await LoadExistingJournalRefsAsync(companyId, ct);
            var seenBatchRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var ownsTransaction = _context.Database.CurrentTransaction == null && _context.Database.IsRelational();
            await using var transaction = ownsTransaction
                ? await _context.Database.BeginTransactionAsync(ct)
                : null;

            decimal totalImportedAmount = 0m;
            int? batchFyId = request.FinancialYearId ?? openFys.FirstOrDefault(f => f.IsCurrent)?.Id ?? openFys.FirstOrDefault()?.Id;

            try
            {
                int rowIdx = 0;
                foreach (var row in request.Rows)
                {
                    rowIdx++;
                    var rowLabel = row.RowNumber > 0 ? $"Row {row.RowNumber}" : $"Row {rowIdx}";

                    if (!row.Selected)
                    {
                        response.SkippedCount++;
                        continue;
                    }

                    var savepoint = (transaction != null && !request.AtomicAllOrNothing)
                        ? $"voucher_{rowIdx}"
                        : null;
                    if (savepoint != null)
                        await transaction!.CreateSavepointAsync(savepoint, ct);

                    try
                    {
                        var (isValid, normalizedType, resolvedDate, resolvedFyId, debitAccId, creditAccId, errorMsg) =
                            ValidateAndResolveForCommit(row, lookup, openFys, request.FinancialYearId);

                        if (!isValid || !resolvedDate.HasValue || !resolvedFyId.HasValue || !debitAccId.HasValue || !creditAccId.HasValue)
                        {
                            if (savepoint != null)
                                await transaction!.RollbackToSavepointAsync(savepoint, ct);
                            response.SkippedCount++;
                            response.Errors.Add($"{rowLabel}: {errorMsg ?? "Invalid voucher row."}");
                            continue;
                        }

                        var instrNo = string.IsNullOrWhiteSpace(row.InstrumentNo) ? null : row.InstrumentNo.Trim();
                        var dupReason = CheckDuplicate(normalizedType, instrNo, existingRefs, seenBatchRefs);
                        if ((row.IsDuplicate || dupReason != null) && request.SkipDuplicates)
                        {
                            if (savepoint != null)
                                await transaction!.RollbackToSavepointAsync(savepoint, ct);
                            response.SkippedCount++;
                            continue;
                        }

                        var voucherDateUtc = DateTime.SpecifyKind(resolvedDate.Value.Date, DateTimeKind.Utc);
                        var narration = !string.IsNullOrWhiteSpace(row.Narration)
                            ? row.Narration.Trim()
                            : (instrNo != null
                                ? $"{normalizedType} Bulk Import (Ref: {instrNo})"
                                : $"{normalizedType} Bulk Import");
                        var lineRemarks = !string.IsNullOrWhiteSpace(row.Narration) ? row.Narration.Trim() : string.Empty;

                        var dto = new VoucherCreateUpdateDto
                        {
                            CompanyId = companyId,
                            FinancialYearId = resolvedFyId.Value,
                            VoucherDate = voucherDateUtc,
                            VoucherType = normalizedType,
                            VoucherNo = null,
                            Narration = narration,
                            InstrumentType = string.IsNullOrWhiteSpace(row.InstrumentType) ? null : row.InstrumentType.Trim(),
                            InstrumentNo = instrNo,
                            InstrumentDate = instrNo != null ? voucherDateUtc : null,
                            Lines = new List<VoucherLineDto>
                            {
                                new()
                                {
                                    AccountId = debitAccId.Value,
                                    Debit = row.Amount,
                                    Credit = 0m,
                                    Remarks = lineRemarks
                                },
                                new()
                                {
                                    AccountId = creditAccId.Value,
                                    Debit = 0m,
                                    Credit = row.Amount,
                                    Remarks = lineRemarks
                                }
                            }
                        };

                        var created = await _voucherService.CreateVoucherAsync(dto, username);
                        if (request.AutoPost)
                        {
                            created = await _voucherService.PostVoucherAsync(created.Id, companyId, username);
                            response.PostedCount++;
                        }

                        response.ImportedCount++;
                        response.CreatedVoucherIds.Add(created.Id);
                        response.CreatedVoucherNos.Add(created.VoucherNo);
                        totalImportedAmount += row.Amount;
                        batchFyId ??= resolvedFyId.Value;

                        if (!string.IsNullOrWhiteSpace(instrNo))
                            seenBatchRefs.Add($"{NormalizeKey(normalizedType)}|{NormalizeKey(instrNo)}");
                    }
                    catch (Exception ex)
                    {
                        if (savepoint != null)
                            await transaction!.RollbackToSavepointAsync(savepoint, ct);
                        _context.ChangeTracker.Clear();
                        response.SkippedCount++;
                        response.Errors.Add($"{rowLabel}: {ex.Message}");
                    }
                }

                response.ErrorCount = response.Errors.Count;

                if (request.AtomicAllOrNothing && response.Errors.Count > 0)
                    throw new ValidationException(string.Join("; ", response.Errors));

                var rawFileName = string.IsNullOrWhiteSpace(request.FileName) ? "voucher-import" : request.FileName.Trim();
                var safeFileName = rawFileName.Length > 260 ? rawFileName[..260] : rawFileName;

                var batch = new ImportBatch
                {
                    CompanyId = companyId,
                    FinancialYearId = batchFyId,
                    EntityType = "Voucher",
                    FileName = safeFileName,
                    FileHash = request.FileHash ?? string.Empty,
                    IdempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey) ? null : request.IdempotencyKey.Trim(),
                    AtomicAllOrNothing = request.AtomicAllOrNothing,
                    TotalRows = request.Rows.Count,
                    ImportedCount = response.ImportedCount,
                    SkippedCount = response.SkippedCount,
                    ErrorCount = response.Errors.Count,
                    TotalOpeningDebit = totalImportedAmount,
                    TotalOpeningCredit = totalImportedAmount,
                    Status = "Committed",
                    CreatedBy = username,
                    CreatedAt = DateTime.UtcNow
                };
                _context.ImportBatches.Add(batch);

                _context.AuditLogs.Add(new AuditLog
                {
                    CompanyId = companyId,
                    Username = username,
                    ActorId = username,
                    ActorType = ActorType.User,
                    Action = "ImportCommitted",
                    EntityType = "Voucher",
                    EntityId = companyId,
                    NewValues = JsonSerializer.Serialize(new
                    {
                        importType = "Vouchers",
                        importedCount = response.ImportedCount,
                        postedCount = response.PostedCount,
                        skippedCount = response.SkippedCount,
                        errorsCount = response.Errors.Count,
                        totalAmount = totalImportedAmount
                    }),
                    Timestamp = DateTime.UtcNow
                });

                await _context.SaveChangesAsync(ct);
                response.ImportBatchId = batch.Id;

                if (transaction != null)
                    await transaction.CommitAsync(ct);

                return response;
            }
            catch
            {
                if (transaction != null)
                    await transaction.RollbackAsync(ct);
                throw;
            }
        }

        private async Task EnrichAndValidateAsync(
            int companyId,
            List<VoucherBulkImportRowDto> rows,
            List<string> warnings,
            int? financialYearId,
            CancellationToken ct)
        {
            var lookup = await BuildAccountLookupAsync(companyId, ct);
            var openFys = await LoadOpenFinancialYearsAsync(companyId, financialYearId, ct);
            var existingRefs = await LoadExistingJournalRefsAsync(companyId, ct);
            var seenFileRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var row in rows)
            {
                var errors = new List<string>();

                var (typeOk, normalizedType, typeErr) = NormalizeVoucherType(row.VoucherType);
                if (typeOk)
                    row.VoucherType = normalizedType;
                else if (typeErr != null)
                    errors.Add(typeErr);

                if (!row.VoucherDate.HasValue)
                {
                    errors.Add(string.IsNullOrWhiteSpace(row.RawDate)
                        ? "Voucher date is required."
                        : $"Invalid voucher date '{row.RawDate}'.");
                }
                else
                {
                    var matchingFy = FindMatchingFy(openFys, row.VoucherDate.Value);
                    if (matchingFy == null)
                    {
                        errors.Add(financialYearId.HasValue
                            ? $"Voucher date {row.VoucherDate.Value:dd/MM/yyyy} is outside the selected Financial Year."
                            : $"Voucher date {row.VoucherDate.Value:dd/MM/yyyy} is outside any open Financial Year.");
                    }
                    else
                    {
                        row.FinancialYearId = matchingFy.Id;
                    }
                }

                if (row.Amount <= 0m)
                    errors.Add("Amount must be greater than 0.");

                var fromMatch = ResolveAccount(row.FromAccountName, lookup);
                if (fromMatch.HasValue)
                {
                    row.CreditAccountId = fromMatch.Value.Id;
                    row.CreditAccountName = fromMatch.Value.Name;
                }
                else
                {
                    errors.Add(string.IsNullOrWhiteSpace(row.FromAccountName)
                        ? "From Account (Credit) is required."
                        : $"From Account '{row.FromAccountName}' could not be resolved.");
                }

                var toMatch = ResolveAccount(row.ToAccountName, lookup);
                if (toMatch.HasValue)
                {
                    row.DebitAccountId = toMatch.Value.Id;
                    row.DebitAccountName = toMatch.Value.Name;
                }
                else
                {
                    errors.Add(string.IsNullOrWhiteSpace(row.ToAccountName)
                        ? "To Account (Debit) is required."
                        : $"To Account '{row.ToAccountName}' could not be resolved.");
                }

                if (row.DebitAccountId.HasValue && row.CreditAccountId.HasValue &&
                    row.DebitAccountId.Value == row.CreditAccountId.Value)
                {
                    errors.Add($"Debit and Credit accounts cannot be the same ('{row.DebitAccountName ?? row.FromAccountName}').");
                }

                if (typeOk)
                    ValidateContraAccounts(normalizedType, row.CreditAccountId, row.DebitAccountId, lookup, errors);

                row.ValidationError = errors.Count > 0 ? string.Join("; ", errors) : null;

                var instrNo = string.IsNullOrWhiteSpace(row.InstrumentNo) ? null : row.InstrumentNo.Trim();
                if (instrNo != null)
                {
                    var dupReason = CheckDuplicate(normalizedType, instrNo, existingRefs, seenFileRefs);
                    if (dupReason != null)
                    {
                        row.IsDuplicate = true;
                        row.DuplicateReason = dupReason;
                        warnings.Add($"Row {row.RowNumber}: {dupReason}");
                    }
                    else
                    {
                        seenFileRefs.Add($"{NormalizeKey(normalizedType)}|{NormalizeKey(instrNo)}");
                    }
                }
            }
        }

        private (bool IsValid, string NormalizedType, DateTime? Date, int? FyId, int? DebitAccountId, int? CreditAccountId, string? Error)
            ValidateAndResolveForCommit(
                VoucherBulkImportRowDto row,
                AccountLookup lookup,
                List<FinancialYear> openFys,
                int? requestedFyId)
        {
            var errors = new List<string>();

            var (typeOk, normalizedType, typeErr) = NormalizeVoucherType(row.VoucherType);
            if (!typeOk && typeErr != null)
                errors.Add(typeErr);

            DateTime? resolvedDate = row.VoucherDate;
            if (!resolvedDate.HasValue && !string.IsNullOrWhiteSpace(row.RawDate))
                resolvedDate = ParseFlexibleDate(row.RawDate);

            int? resolvedFyId = null;
            if (!resolvedDate.HasValue)
            {
                errors.Add("Valid voucher date is required.");
            }
            else
            {
                var matchingFy = FindMatchingFy(openFys, resolvedDate.Value);
                if (matchingFy == null)
                {
                    errors.Add(requestedFyId.HasValue
                        ? $"Voucher date {resolvedDate.Value:dd/MM/yyyy} is outside the selected Financial Year."
                        : $"Voucher date {resolvedDate.Value:dd/MM/yyyy} is outside any open Financial Year.");
                }
                else
                {
                    resolvedFyId = matchingFy.Id;
                }
            }

            if (row.Amount <= 0m)
                errors.Add("Amount must be greater than 0.");

            int? creditAccountId = ResolveAccountIdForCommit(row.CreditAccountId, row.FromAccountName, lookup);
            if (!creditAccountId.HasValue)
            {
                errors.Add(string.IsNullOrWhiteSpace(row.FromAccountName)
                    ? "From Account (Credit) is required."
                    : $"From Account '{row.FromAccountName}' could not be resolved.");
            }

            int? debitAccountId = ResolveAccountIdForCommit(row.DebitAccountId, row.ToAccountName, lookup);
            if (!debitAccountId.HasValue)
            {
                errors.Add(string.IsNullOrWhiteSpace(row.ToAccountName)
                    ? "To Account (Debit) is required."
                    : $"To Account '{row.ToAccountName}' could not be resolved.");
            }

            if (debitAccountId.HasValue && creditAccountId.HasValue && debitAccountId.Value == creditAccountId.Value)
                errors.Add("Debit and Credit accounts cannot be the same.");

            if (typeOk)
                ValidateContraAccounts(normalizedType, creditAccountId, debitAccountId, lookup, errors);

            return (
                errors.Count == 0,
                normalizedType,
                resolvedDate,
                resolvedFyId,
                debitAccountId,
                creditAccountId,
                errors.Count > 0 ? string.Join("; ", errors) : null);
        }

        private static void ValidateContraAccounts(
            string normalizedType,
            int? creditAccountId,
            int? debitAccountId,
            AccountLookup lookup,
            List<string> errors)
        {
            if (!string.Equals(normalizedType, "Contra", StringComparison.OrdinalIgnoreCase))
                return;

            if (creditAccountId.HasValue &&
                lookup.ActiveAccountsById.TryGetValue(creditAccountId.Value, out var crMeta) &&
                !VoucherService.IsCashOrBankAccount(crMeta.AccountGroup, crMeta.AccountCode))
            {
                errors.Add($"Contra voucher allows only Cash-in-hand or Bank Accounts ledgers. From Account '{crMeta.Name}' is not Cash or Bank.");
            }

            if (debitAccountId.HasValue &&
                lookup.ActiveAccountsById.TryGetValue(debitAccountId.Value, out var drMeta) &&
                !VoucherService.IsCashOrBankAccount(drMeta.AccountGroup, drMeta.AccountCode))
            {
                errors.Add($"Contra voucher allows only Cash-in-hand or Bank Accounts ledgers. To Account '{drMeta.Name}' is not Cash or Bank.");
            }
        }

        private async Task<AccountLookup> BuildAccountLookupAsync(int companyId, CancellationToken ct)
        {
            var accounts = await _context.Accounts
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId && a.IsActive)
                .Select(a => new { a.Id, a.AccountName, a.AccountCode, a.AccountGroup })
                .ToListAsync(ct);

            var activeById = accounts.ToDictionary(
                a => a.Id,
                a => new AccountMeta(a.Id, a.AccountName, a.AccountGroup, a.AccountCode));
            var byName = new Dictionary<string, (int Id, string Name)>(StringComparer.OrdinalIgnoreCase);
            var byAlnum = new Dictionary<string, (int Id, string Name)>(StringComparer.OrdinalIgnoreCase);

            foreach (var a in accounts)
            {
                var nameKey = NormalizeKey(a.AccountName);
                if (!string.IsNullOrEmpty(nameKey))
                {
                    byName.TryAdd(nameKey, (a.Id, a.AccountName));
                    var alnum = NormalizeAlnum(a.AccountName);
                    if (!string.IsNullOrEmpty(alnum))
                        byAlnum.TryAdd(alnum, (a.Id, a.AccountName));
                }
            }

            foreach (var a in accounts)
            {
                if (!string.IsNullOrWhiteSpace(a.AccountCode))
                    byName.TryAdd(NormalizeKey(a.AccountCode), (a.Id, a.AccountName));
            }

            var parties = await _context.Parties
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .Select(p => new { p.Id, p.PartyName, p.AccountId })
                .ToListAsync(ct);

            var partyAccountMap = new Dictionary<int, (int AccountId, string AccountName)>();
            foreach (var p in parties)
            {
                if (!activeById.TryGetValue(p.AccountId, out var accMeta))
                    continue;

                partyAccountMap[p.Id] = (p.AccountId, accMeta.Name);
                var pKey = NormalizeKey(p.PartyName);
                if (!string.IsNullOrEmpty(pKey))
                {
                    byName.TryAdd(pKey, (p.AccountId, accMeta.Name));
                    var pAlnum = NormalizeAlnum(p.PartyName);
                    if (!string.IsNullOrEmpty(pAlnum))
                        byAlnum.TryAdd(pAlnum, (p.AccountId, accMeta.Name));
                }
            }

            var aliases = await _context.PartyAliases
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(pa => pa.CompanyId == companyId)
                .Select(pa => new { pa.PartyId, pa.AliasName, pa.NormalizedAlias })
                .ToListAsync(ct);

            foreach (var pa in aliases)
            {
                if (!partyAccountMap.TryGetValue(pa.PartyId, out var target))
                    continue;

                if (!string.IsNullOrWhiteSpace(pa.AliasName))
                {
                    var aliasKey = NormalizeKey(pa.AliasName);
                    if (!string.IsNullOrEmpty(aliasKey))
                        byName.TryAdd(aliasKey, target);

                    var aliasAlnum = NormalizeAlnum(pa.AliasName);
                    if (!string.IsNullOrEmpty(aliasAlnum))
                        byAlnum.TryAdd(aliasAlnum, target);
                }

                if (!string.IsNullOrWhiteSpace(pa.NormalizedAlias))
                    byAlnum.TryAdd(pa.NormalizedAlias.Trim().ToLowerInvariant(), target);
            }

            return new AccountLookup(activeById, byName, byAlnum);
        }

        private async Task<List<FinancialYear>> LoadOpenFinancialYearsAsync(
            int companyId,
            int? financialYearId,
            CancellationToken ct)
        {
            var query = _context.FinancialYears
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(f => f.CompanyId == companyId && !f.IsClosed);

            if (financialYearId.HasValue)
                query = query.Where(f => f.Id == financialYearId.Value);

            return await query
                .OrderByDescending(f => f.IsCurrent)
                .ThenByDescending(f => f.StartDate)
                .ToListAsync(ct);
        }

        private async Task<List<ExistingJournalRef>> LoadExistingJournalRefsAsync(int companyId, CancellationToken ct)
        {
            return await _context.Journals
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(j => j.CompanyId == companyId &&
                            j.Status != JournalStatus.Reversed &&
                            j.InstrumentNo != null &&
                            j.InstrumentNo != "")
                .Select(j => new ExistingJournalRef(j.VoucherType, j.InstrumentNo))
                .ToListAsync(ct);
        }

        private static FinancialYear? FindMatchingFy(List<FinancialYear> openFys, DateTime date)
        {
            var d = date.Date;
            return openFys.FirstOrDefault(f => f.StartDate.Date <= d && f.EndDate.Date >= d);
        }

        private static (int Id, string Name)? ResolveAccount(string? rawName, AccountLookup lookup)
        {
            if (string.IsNullOrWhiteSpace(rawName))
                return null;

            var key = NormalizeKey(rawName);
            if (!string.IsNullOrEmpty(key) && lookup.ByName.TryGetValue(key, out var exact))
                return exact;

            var alnum = NormalizeAlnum(rawName);
            if (!string.IsNullOrEmpty(alnum) && lookup.ByAlnum.TryGetValue(alnum, out var fuzzy))
                return fuzzy;

            return null;
        }

        private static int? ResolveAccountIdForCommit(int? explicitId, string? rawName, AccountLookup lookup)
        {
            if (explicitId.HasValue && explicitId.Value > 0 && lookup.ActiveAccountsById.ContainsKey(explicitId.Value))
                return explicitId.Value;

            return ResolveAccount(rawName, lookup)?.Id;
        }

        private static string? CheckDuplicate(
            string voucherType,
            string? instrNo,
            List<ExistingJournalRef> existingRefs,
            HashSet<string> seenRefs)
        {
            if (string.IsNullOrWhiteSpace(instrNo))
                return null;

            var normType = NormalizeKey(voucherType);
            var normInstr = NormalizeKey(instrNo);
            var batchKey = $"{normType}|{normInstr}";
            if (seenRefs.Contains(batchKey))
                return $"Duplicate {voucherType} Ref/UTR '{instrNo}' within import batch";

            foreach (var existing in existingRefs)
            {
                if (!string.Equals(NormalizeKey(existing.VoucherType), normType, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!string.IsNullOrWhiteSpace(existing.InstrumentNo) &&
                    string.Equals(NormalizeKey(existing.InstrumentNo), normInstr, StringComparison.OrdinalIgnoreCase))
                {
                    return $"Ref/UTR '{instrNo}' already exists in an existing {voucherType} voucher";
                }
            }

            return null;
        }

        private static List<VoucherBulkImportRowDto> ParseTabularRows(List<List<string>> rawRows)
        {
            if (rawRows.Count < 2)
                throw new BusinessException("File must contain a header row and at least one data row.");

            int headerIdx = -1;
            int nonEmptyScanned = 0;
            List<string>? headers = null;

            for (int i = 0; i < rawRows.Count; i++)
            {
                var row = rawRows[i];
                if (row.All(string.IsNullOrWhiteSpace)) continue;
                nonEmptyScanned++;

                var norm = row.Select(NormalizeHeader).ToList();
                int matches = norm.Count(h => !string.IsNullOrEmpty(h) && VoucherHeaderTokens.Contains(h));
                if (matches >= 2)
                {
                    headerIdx = i;
                    headers = norm;
                    break;
                }

                if (nonEmptyScanned >= 15) break;
            }

            if (headerIdx == -1)
            {
                headerIdx = 0;
                headers = rawRows[0].Select(NormalizeHeader).ToList();
            }

            var result = new List<VoucherBulkImportRowDto>();

            for (int r = headerIdx + 1; r < rawRows.Count; r++)
            {
                var cells = rawRows[r];
                if (cells.All(string.IsNullOrWhiteSpace)) continue;

                string Get(params string[] keys)
                {
                    foreach (var key in keys)
                    {
                        for (int c = 0; c < headers!.Count && c < cells.Count; c++)
                        {
                            if (headers[c] == key && !string.IsNullOrWhiteSpace(cells[c]))
                                return cells[c].Trim();
                        }
                    }
                    return string.Empty;
                }

                var rawDate = Get("date", "voucherdate", "txdate", "txndate", "entrydate");
                var rawType = Get("vouchertype", "type", "vchtype");
                var fromAccount = Get("fromaccountcredit", "creditaccount", "fromaccount", "creditledger", "fromledger", "craccount", "paidfrom", "sourceaccount");
                var toAccount = Get("toaccountdebit", "debitaccount", "toaccount", "debitledger", "toledger", "draccount", "paidto", "destinationaccount");
                var rawAmount = Get("amount", "amountrs", "amountinr", "amt", "value");
                var instrNo = Get("utrrefno", "utrno", "utr", "refno", "ref", "reference", "referenceno", "instrumentno", "chequeno", "chqno", "transactionid", "txnid");
                var instrType = Get("instrumenttype", "paymentmode", "mode", "channel");
                var narration = Get("narration", "remarks", "description", "particulars", "notes");

                var firstNonEmpty = cells.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))?.Trim() ?? string.Empty;
                if (IsSummaryTotalRow(firstNonEmpty, rawDate, rawType, fromAccount, toAccount))
                    continue;

                var parsedDate = ParseFlexibleDate(rawDate);
                var amount = ParseAmount(rawAmount);

                result.Add(new VoucherBulkImportRowDto
                {
                    RowNumber = r + 1,
                    VoucherDate = parsedDate,
                    RawDate = rawDate,
                    VoucherType = string.IsNullOrWhiteSpace(rawType) ? "Contra" : CollapseSpaces(rawType),
                    FromAccountName = CollapseSpaces(fromAccount),
                    ToAccountName = CollapseSpaces(toAccount),
                    Amount = amount,
                    InstrumentNo = string.IsNullOrWhiteSpace(instrNo) ? null : CollapseSpaces(instrNo),
                    InstrumentType = string.IsNullOrWhiteSpace(instrType) ? null : CollapseSpaces(instrType),
                    Narration = string.IsNullOrWhiteSpace(narration) ? null : CollapseSpaces(narration)
                });
            }

            return result;
        }

        private static bool IsSummaryTotalRow(
            string firstNonEmpty,
            string rawDate,
            string rawType,
            string fromAccount,
            string toAccount)
        {
            static bool IsTotalToken(string? text)
            {
                if (string.IsNullOrWhiteSpace(text)) return false;
                var cleaned = CollapseSpaces(text).TrimEnd(':', '-', '.');
                if (TotalLabels.Contains(cleaned)) return true;
                return cleaned.StartsWith("GRAND TOTAL", StringComparison.OrdinalIgnoreCase)
                    || cleaned.StartsWith("SUB TOTAL", StringComparison.OrdinalIgnoreCase)
                    || cleaned.StartsWith("SUBTOTAL", StringComparison.OrdinalIgnoreCase)
                    || cleaned.StartsWith("TOTAL ", StringComparison.OrdinalIgnoreCase);
            }

            bool hasTotalLabel = IsTotalToken(firstNonEmpty)
                || IsTotalToken(rawDate)
                || IsTotalToken(rawType)
                || IsTotalToken(fromAccount)
                || IsTotalToken(toAccount);

            if (!hasTotalLabel)
                return false;

            bool dateMissingOrTotal = string.IsNullOrWhiteSpace(rawDate)
                || IsTotalToken(rawDate)
                || !ParseFlexibleDate(rawDate).HasValue;
            bool missingAccounts = string.IsNullOrWhiteSpace(fromAccount) || string.IsNullOrWhiteSpace(toAccount);

            return dateMissingOrTotal && (missingAccounts || IsTotalToken(rawDate) || IsTotalToken(firstNonEmpty));
        }

        private static (bool IsValid, string NormalizedType, string? Error) NormalizeVoucherType(string? rawType)
        {
            if (string.IsNullOrWhiteSpace(rawType))
                return (true, "Contra", null);

            var key = CollapseSpaces(rawType).ToLowerInvariant();
            return key switch
            {
                "contra" => (true, "Contra", null),
                "receipt" or "rcpt" => (true, "Receipt", null),
                "payment" or "pymt" or "pmt" => (true, "Payment", null),
                "journal" or "jrnl" or "jv" => (true, "Journal", null),
                _ => (false, CollapseSpaces(rawType), $"Unsupported voucher type '{rawType.Trim()}'. Expected Contra, Receipt, Payment, or Journal.")
            };
        }

        private static decimal ParseAmount(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return 0m;
            var cleaned = raw
                .Replace(",", string.Empty)
                .Replace("₹", string.Empty)
                .Replace("Rs.", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace("Rs", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace("INR", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Trim();

            return decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var val) ? val : 0m;
        }

        private static DateTime? ParseFlexibleDate(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var trimmed = raw.Trim();

            if (DateTime.TryParseExact(trimmed, SupportedDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var dt))
                return DateTime.SpecifyKind(dt.Date, DateTimeKind.Utc);

            if (double.TryParse(trimmed, NumberStyles.Any, CultureInfo.InvariantCulture, out var serial) &&
                serial >= 20000d && serial <= 80000d)
            {
                var oaDate = DateTime.FromOADate(serial);
                return DateTime.SpecifyKind(oaDate.Date, DateTimeKind.Utc);
            }

            if (DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out dt))
                return DateTime.SpecifyKind(dt.Date, DateTimeKind.Utc);

            return null;
        }

        private static List<List<string>> ReadXlsxRows(byte[] fileBytes)
        {
            using var ms = new MemoryStream(fileBytes);
            using var wb = new XLWorkbook(ms);
            var ws = wb.Worksheets.FirstOrDefault()
                ?? throw new BusinessException("Excel workbook contains no worksheets.");
            var range = ws.RangeUsed();
            if (range == null) return new List<List<string>>();

            var rows = new List<List<string>>(range.RowCount());
            int cols = range.ColumnCount();
            for (int r = 1; r <= range.RowCount(); r++)
            {
                var row = new List<string>(cols);
                for (int c = 1; c <= cols; c++)
                {
                    var cell = range.Cell(r, c);
                    if (cell.Value.IsDateTime)
                        row.Add(cell.Value.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    else if (cell.Value.IsNumber)
                        row.Add(cell.Value.GetNumber().ToString(CultureInfo.InvariantCulture));
                    else
                        row.Add(cell.GetFormattedString().Trim());
                }
                rows.Add(row);
            }
            return rows;
        }

        private static List<List<string>> ReadCsvRows(byte[] fileBytes)
        {
            var text = Encoding.UTF8.GetString(fileBytes);
            if (text.Length > 0 && text[0] == '\uFEFF')
                text = text[1..];

            var lines = text.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
            var rows = new List<List<string>>(lines.Length);
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                rows.Add(ParseCsvLine(line));
            }
            return rows;
        }

        private static List<string> ParseCsvLine(string line)
        {
            var cells = new List<string>();
            var current = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (ch == '"')
                {
                    if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else inQuotes = !inQuotes;
                }
                else if (ch == ',' && !inQuotes)
                {
                    cells.Add(current.ToString().Trim());
                    current.Clear();
                }
                else current.Append(ch);
            }
            cells.Add(current.ToString().Trim());
            return cells;
        }

        private static string NormalizeHeader(string header)
        {
            var sb = new StringBuilder(header.Length);
            foreach (var ch in header)
            {
                if (char.IsLetterOrDigit(ch))
                    sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        private static string NormalizeAlnum(string input)
        {
            var sb = new StringBuilder(input.Length);
            foreach (var ch in input.Trim())
            {
                if (char.IsLetterOrDigit(ch))
                    sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        private static string CollapseSpaces(string input)
            => MultiSpaceRegex.Replace(input.Trim(), " ");

        private static string NormalizeKey(string input)
            => CollapseSpaces(input).ToUpperInvariant();
    }
}
