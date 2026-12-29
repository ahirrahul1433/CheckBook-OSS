using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Common.Helpers;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Reports.Accounting.Interfaces;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Accounting.Services
{
    public class VoucherService(ApplicationDbContext dbContext, ISequenceService sequenceService, IPeriodLockService periodLockService) : IVoucherService
    {
        private readonly ApplicationDbContext _dbContext = dbContext;
        private readonly ISequenceService _sequenceService = sequenceService;
        private readonly IPeriodLockService _periodLockService = periodLockService;

        internal static bool IsCashOrBankAccount(string? accountGroup, string? accountCode)
        {
            var group = (accountGroup ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(group))
            {
                return string.Equals(group, "Cash-in-hand", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(group, "Bank Accounts", StringComparison.OrdinalIgnoreCase);
            }

            var code = (accountCode ?? string.Empty).Trim();
            return string.Equals(code, "AST001", StringComparison.OrdinalIgnoreCase)
                || string.Equals(code, "AST002", StringComparison.OrdinalIgnoreCase);
        }

        private async Task ValidateVoucherAsync(int? companyId, int financialYearId, DateTime voucherDate, string? voucherType, IEnumerable<VoucherLineDto> lines, int? excludeJournalId = null)
        {
            DateValidationHelper.ValidateRequiredDate(voucherDate, "VoucherDate");

            // 1. Double Entry & Line Sign Rules
            foreach (var line in lines)
            {
                if (line.Debit < 0m || line.Credit < 0m)
                    throw new InvalidOperationException("Voucher lines cannot have negative Debit or Credit amounts.");
                if (line.Debit > 0m && line.Credit > 0m)
                    throw new InvalidOperationException("Voucher line cannot have both Debit and Credit greater than zero.");
                if (line.Debit == 0m && line.Credit == 0m)
                    throw new InvalidOperationException("Voucher lines cannot have zero Debit and Credit.");
            }

            decimal totalDebit = lines.Sum(l => l.Debit);
            decimal totalCredit = lines.Sum(l => l.Credit);

            if (totalDebit != totalCredit)
            {
                throw new InvalidOperationException($"Voucher is not balanced. Total Debit: {totalDebit}, Total Credit: {totalCredit}");
            }

            if (totalDebit == 0)
            {
                throw new InvalidOperationException("Voucher must have a non-zero value.");
            }
            if (lines.Count() < 2)
            {
                throw new InvalidOperationException("Voucher must have at least 2 lines.");
            }

            // 2. Financial Year Rule
            var fy = await _dbContext.FinancialYears.FindAsync(financialYearId);
            if (fy == null || fy.CompanyId != companyId)
                throw new ArgumentException("Invalid Financial Year or Company");

            if (voucherDate < fy.StartDate || voucherDate > fy.EndDate)
            {
                throw new ArgumentException($"Voucher date {voucherDate:yyyy-MM-dd} is outside Financial Year {fy.YearName}");
            }
            
            if (fy.IsClosed)
            {
                throw new InvalidOperationException("Cannot post to a closed Financial Year.");
            }

            // 3. Accounts Rule
            var lineList = lines as IList<VoucherLineDto> ?? lines.ToList();
            var accountIds = lineList.Select(l => l.AccountId).Distinct().ToList();
            var accounts = await _dbContext.Accounts
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId && accountIds.Contains(a.Id))
                .Select(a => new { a.Id, a.AccountName, a.AccountGroup, a.AccountCode, a.IsActive })
                .ToListAsync();

            if (accounts.Count != accountIds.Count)
            {
                throw new ArgumentException("One or more accounts do not exist in this company.");
            }

            var inactiveAccount = accounts.FirstOrDefault(a => !a.IsActive);
            if (inactiveAccount != null)
            {
                throw new BusinessException(
                    $"Account '{inactiveAccount.AccountName}' is inactive and cannot be used for voucher posting.",
                    "ACCOUNT_INACTIVE",
                    400);
            }

            var debitAccountIds = lineList.Where(l => l.Debit > 0m).Select(l => l.AccountId).ToHashSet();
            var creditAccountIds = lineList.Where(l => l.Credit > 0m).Select(l => l.AccountId).ToHashSet();
            var sameAccountId = debitAccountIds.FirstOrDefault(id => creditAccountIds.Contains(id));
            if (sameAccountId != 0)
            {
                var accName = accounts.FirstOrDefault(a => a.Id == sameAccountId)?.AccountName ?? $"#{sameAccountId}";
                throw new BusinessException(
                    $"Account '{accName}' cannot be both debited and credited in the same voucher.",
                    "SAME_ACCOUNT_DEBIT_CREDIT",
                    400);
            }

            if (string.Equals(voucherType?.Trim(), "Contra", StringComparison.OrdinalIgnoreCase))
            {
                var nonCashBank = accounts.FirstOrDefault(a => !IsCashOrBankAccount(a.AccountGroup, a.AccountCode));
                if (nonCashBank != null)
                {
                    var ledgerGroup = string.IsNullOrWhiteSpace(nonCashBank.AccountGroup)
                        ? nonCashBank.AccountCode
                        : nonCashBank.AccountGroup;
                    throw new BusinessException(
                        $"Contra voucher allows only Cash-in-hand or Bank Accounts ledgers. '{nonCashBank.AccountName}' ({ledgerGroup}) is not allowed.",
                        "CONTRA_INVALID_ACCOUNT",
                        400);
                }
            }

            // 4. Invoice Allocation Rule
            var allocatedLines = lines.Where(l => l.InvoiceId.HasValue).ToList();
            if (allocatedLines.Count > 0)
            {
                var invoiceIds = allocatedLines.Select(l => l.InvoiceId!.Value).Distinct().ToList();

                var invoiceMap = await _dbContext.Invoices
                    .AsNoTracking()
                    .Where(i => invoiceIds.Contains(i.Id))
                    .Select(i => new
                    {
                        i.Id,
                        i.CompanyId,
                        i.PartyId,
                        i.InvoiceType,
                        i.IsCancelled,
                        PartyAccountId = i.Party != null ? (int?)i.Party.AccountId : null
                    })
                    .ToDictionaryAsync(i => i.Id);

                var pastLinesQuery = _dbContext.JournalLines
                    .AsNoTracking()
                    .Where(jl => jl.Journal!.CompanyId == companyId &&
                                 jl.InvoiceId.HasValue &&
                                 invoiceIds.Contains(jl.InvoiceId.Value) &&
                                 (jl.Journal.Status == JournalStatus.Posted ||
                                  jl.Journal.Status == JournalStatus.Reversed));

                if (excludeJournalId.HasValue)
                {
                    pastLinesQuery = pastLinesQuery.Where(jl => jl.JournalId != excludeJournalId.Value);
                }

                var pastTotalsMap = await pastLinesQuery
                    .GroupBy(jl => new { InvoiceId = jl.InvoiceId!.Value, jl.AccountId })
                    .Select(g => new
                    {
                        g.Key.InvoiceId,
                        g.Key.AccountId,
                        Debit = g.Sum(x => x.Debit),
                        Credit = g.Sum(x => x.Credit)
                    })
                    .ToDictionaryAsync(x => (x.InvoiceId, x.AccountId));

                var runningAllocatedByInvoice = new Dictionary<int, (decimal Debit, decimal Credit)>();

                foreach (var line in allocatedLines)
                {
                    var invoiceId = line.InvoiceId!.Value;
                    if (!invoiceMap.TryGetValue(invoiceId, out var inv) || inv.CompanyId != companyId)
                        throw new ArgumentException($"Invoice {invoiceId} not found or belongs to a different company.");

                    if (inv.IsCancelled)
                        throw new InvalidOperationException($"Cannot allocate voucher against cancelled Invoice {inv.Id}.");

                    if (!inv.PartyAccountId.HasValue || inv.PartyAccountId.Value != line.AccountId)
                        throw new ArgumentException($"Line Account {line.AccountId} does not match the party account {inv.PartyAccountId} for Invoice {inv.Id}.");

                    pastTotalsMap.TryGetValue((inv.Id, inv.PartyAccountId.Value), out var past);
                    runningAllocatedByInvoice.TryGetValue(inv.Id, out var pending);
                    decimal pastDebit = (past?.Debit ?? 0m) + pending.Debit;
                    decimal pastCredit = (past?.Credit ?? 0m) + pending.Credit;

                    decimal currentOutstanding = 0;
                    if (inv.InvoiceType == "Sales" || inv.InvoiceType == "PurchaseReturn")
                    {
                        currentOutstanding = pastDebit - pastCredit;
                        if (line.Credit > currentOutstanding && line.Credit > 0)
                            throw new InvalidOperationException($"Allocation of {line.Credit} exceeds outstanding {currentOutstanding} for Invoice {inv.Id}");
                    }
                    else if (inv.InvoiceType == "Purchase" || inv.InvoiceType == "SalesReturn")
                    {
                        currentOutstanding = pastCredit - pastDebit;
                        if (line.Debit > currentOutstanding && line.Debit > 0)
                            throw new InvalidOperationException($"Allocation of {line.Debit} exceeds outstanding {currentOutstanding} for Invoice {inv.Id}");
                    }

                    runningAllocatedByInvoice[inv.Id] = (pending.Debit + line.Debit, pending.Credit + line.Credit);
                }
            }
        }

        private VoucherResponseDto MapToResponse(Journal j)
        {
            return new VoucherResponseDto
            {
                Id = j.Id,
                CompanyId = j.CompanyId,
                FinancialYearId = j.FinancialYearId,
                VoucherDate = j.VoucherDate,
                VoucherType = j.VoucherType,
                VoucherNo = j.VoucherNo,
                Narration = j.Narration,
                IsAutoGenerated = j.IsAutoGenerated,
                InstrumentType = j.InstrumentType,
                InstrumentNo = j.InstrumentNo,
                InstrumentDate = j.InstrumentDate,
                ClearingDate = j.ClearingDate,
                IsReconciled = j.IsReconciled,
                CreatedBy = j.CreatedBy ?? string.Empty,
                IsAudited = j.IsAudited,
                AuditedBy = j.AuditedBy,
                AuditedAt = j.AuditedAt,
                LastAuditUnlockReason = j.LastAuditUnlockReason,
                RequiresReAudit = j.RequiresReAudit,
                Status = j.Status.ToString(),
                TotalAmount = j.Lines?.Sum(l => l.Debit) ?? 0m,
                Lines = j.Lines?.Select(l => new VoucherLineDto
                {
                    Id = l.Id,
                    AccountId = l.AccountId,
                    InvoiceId = l.InvoiceId,
                    Debit = l.Debit,
                    Credit = l.Credit,
                    Remarks = l.Remarks
                }).ToList() ?? new List<VoucherLineDto>()
            };
        }

        public async Task<VoucherResponseDto> CreateVoucherAsync(VoucherCreateUpdateDto dto, string username)
        {
            await ValidateVoucherAsync(dto.CompanyId, dto.FinancialYearId, dto.VoucherDate, dto.VoucherType, dto.Lines);
            await _periodLockService.ValidateVoucherDateAsync((dto.CompanyId ?? 0), dto.VoucherDate);
            await DocumentAuditAndNumberHelper.EnsureGstPeriodOpenAsync(_dbContext, dto.CompanyId ?? 0, dto.VoucherDate, "create a voucher");

            string initialVoucherNo = "DRAFT";
            if (!string.IsNullOrWhiteSpace(dto.VoucherNo))
            {
                initialVoucherNo = DocumentAuditAndNumberHelper.ValidateAndNormalizeDocumentNumber(dto.VoucherNo, "Voucher number", disallowDraft: true);
                var voucherNoLower = initialVoucherNo.Trim().ToLower();
                bool duplicateManualNo = await _dbContext.Journals.AnyAsync(j =>
                    j.CompanyId == dto.CompanyId &&
                    j.FinancialYearId == dto.FinancialYearId &&
                    j.VoucherType == dto.VoucherType &&
                    j.Status != JournalStatus.Reversed &&
                    j.VoucherNo.Trim().ToLower() == voucherNoLower);
                if (duplicateManualNo)
                    throw new DuplicateDocumentNumberException($"Voucher number '{initialVoucherNo}' already exists in this financial year.");
            }

            var journal = new Journal
            {
                CompanyId = dto.CompanyId,
                FinancialYearId = dto.FinancialYearId,
                VoucherDate = dto.VoucherDate,
                VoucherType = dto.VoucherType,
                VoucherNo = initialVoucherNo,
                Narration = dto.Narration,
                InstrumentType = dto.InstrumentType,
                InstrumentNo = dto.InstrumentNo,
                InstrumentDate = dto.InstrumentDate.HasValue ? DateTime.SpecifyKind(dto.InstrumentDate.Value, DateTimeKind.Utc) : null,
                IsAutoGenerated = false,
                IsOpening = false, 
                CreatedBy = username,
                CreatedAt = DateTime.UtcNow,
                Status = JournalStatus.Draft,
                Lines = dto.Lines.Select(l => new JournalLine
                {
                    AccountId = l.AccountId,
                    InvoiceId = l.InvoiceId,
                    Debit = l.Debit,
                    Credit = l.Credit,
                    Remarks = l.Remarks
                }).ToList()
            };

            _dbContext.Journals.Add(journal);
            await _dbContext.SaveChangesAsync();

            return MapToResponse(journal);
        }

        public async Task<VoucherResponseDto> PostVoucherAsync(int id, int? companyId, string username)
        {
            var ownsTransaction = _dbContext.Database.CurrentTransaction == null;
            // Allocation validation reads the posted journal lines for each invoice and then
            // writes the posting journal. Read Committed allows two independent receipts to
            // both validate against the same remaining balance. PostgreSQL Serializable
            // detects that predicate read/write race and aborts one posting instead.
            using var transaction = ownsTransaction
                ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable)
                : null;

            try
            {
                var journal = await _dbContext.Journals.Include(j => j.Lines).FirstOrDefaultAsync(j => j.Id == id);
                if (journal == null) throw new KeyNotFoundException("Voucher not found");
                if (journal.CompanyId != companyId) throw new UnauthorizedAccessException("Cannot access voucher from another company");
                if (journal.Status != JournalStatus.Draft) throw new InvalidOperationException("Only Draft vouchers can be posted.");

                var linesDto = journal.Lines!.Select(l => new VoucherLineDto { AccountId = l.AccountId, InvoiceId = l.InvoiceId, Debit = l.Debit, Credit = l.Credit, Remarks = l.Remarks }).ToList();
                await ValidateVoucherAsync(journal.CompanyId, journal.FinancialYearId, journal.VoucherDate, journal.VoucherType, linesDto, id);
                await DocumentAuditAndNumberHelper.EnsureGstPeriodOpenAsync(_dbContext, journal.CompanyId ?? 0, journal.VoucherDate, "post a voucher");
                await _periodLockService.ValidateVoucherDateAsync((journal.CompanyId ?? 0), journal.VoucherDate);

                string documentType = journal.VoucherType switch
                {
                    "Payment" => DocumentTypes.Payment,
                    "Receipt" => DocumentTypes.Receipt,
                    "Contra" => DocumentTypes.Contra,
                    "CreditNote" => DocumentTypes.CreditNote,
                    "DebitNote" => DocumentTypes.DebitNote,
                    _ => DocumentTypes.Journal
                };

                string resolvedVoucherNo;
                if (!string.IsNullOrWhiteSpace(journal.VoucherNo) &&
                    !string.Equals(journal.VoucherNo, "DRAFT", StringComparison.OrdinalIgnoreCase))
                {
                    resolvedVoucherNo = journal.VoucherNo.Trim();
                    var resolvedLower = resolvedVoucherNo.ToLower();
                    bool duplicatePosted = await _dbContext.Journals.AnyAsync(j =>
                        j.CompanyId == journal.CompanyId &&
                        j.FinancialYearId == journal.FinancialYearId &&
                        j.VoucherType == journal.VoucherType &&
                        j.Status != JournalStatus.Reversed &&
                        j.VoucherNo.Trim().ToLower() == resolvedLower &&
                        j.Id != journal.Id);
                    if (duplicatePosted)
                        throw new DuplicateDocumentNumberException($"Voucher number '{resolvedVoucherNo}' already exists in this financial year.");
                }
                else
                {
                    resolvedVoucherNo = await _sequenceService.GetNextDocumentNumberAsync((journal.CompanyId ?? 0), journal.FinancialYearId, documentType);
                }

                journal.VoucherNo = resolvedVoucherNo;
                journal.Status = JournalStatus.Posted;
                journal.UpdatedBy = username;
                journal.UpdatedAt = DateTime.UtcNow;

                await _dbContext.SaveChangesAsync();
                if (transaction != null)
                {
                    await transaction.CommitAsync();
                }

                return MapToResponse(journal);
            }
            catch
            {
                if (transaction != null)
                {
                    await transaction.RollbackAsync();
                }
                throw;
            }
        }

        public async Task<VoucherResponseDto> UpdateVoucherAsync(int id, VoucherCreateUpdateDto dto, string username)
        {
            var journal = await _dbContext.Journals.Include(j => j.Lines).FirstOrDefaultAsync(j => j.Id == id);
            if (journal == null) throw new KeyNotFoundException("Voucher not found");
            if (journal.CompanyId != dto.CompanyId) throw new UnauthorizedAccessException("Cannot access voucher from another company");
            if (journal.IsAudited)
                throw new DocumentAuditedException("This voucher is audited and locked. Ask an Admin or SuperAdmin to unlock it before editing.");
            if (journal.IsAutoGenerated) throw new InvalidOperationException("Cannot edit an auto-generated voucher.");
            
            if (journal.Status != JournalStatus.Draft) 
                throw new InvalidOperationException("Only Draft vouchers can be edited. Reversal is required for posted vouchers.");

            await ValidateVoucherAsync(dto.CompanyId, dto.FinancialYearId, dto.VoucherDate, dto.VoucherType, dto.Lines, id);
            await DocumentAuditAndNumberHelper.EnsureGstPeriodOpenAsync(_dbContext, journal.CompanyId ?? 0, journal.VoucherDate, "edit a voucher");
            await _periodLockService.ValidateVoucherDateAsync((journal.CompanyId ?? 0), journal.VoucherDate);
            if (journal.VoucherDate.Date != dto.VoucherDate.Date)
            {
                await DocumentAuditAndNumberHelper.EnsureGstPeriodOpenAsync(_dbContext, dto.CompanyId ?? 0, dto.VoucherDate, "move a voucher into");
                await _periodLockService.ValidateVoucherDateAsync((dto.CompanyId ?? 0), dto.VoucherDate);
            }

            if (!string.IsNullOrWhiteSpace(dto.VoucherNo))
            {
                var manualVoucherNo = DocumentAuditAndNumberHelper.ValidateAndNormalizeDocumentNumber(dto.VoucherNo, "Voucher number", disallowDraft: true);
                var manualLower = manualVoucherNo.Trim().ToLower();
                bool duplicateManualNo = await _dbContext.Journals.AnyAsync(j =>
                    j.CompanyId == dto.CompanyId &&
                    j.FinancialYearId == dto.FinancialYearId &&
                    j.VoucherType == dto.VoucherType &&
                    j.Status != JournalStatus.Reversed &&
                    j.VoucherNo.Trim().ToLower() == manualLower &&
                    j.Id != id);
                if (duplicateManualNo)
                    throw new DuplicateDocumentNumberException($"Voucher number '{manualVoucherNo}' already exists in this financial year.");
                journal.VoucherNo = manualVoucherNo;
            }
            if (!string.IsNullOrWhiteSpace(journal.LastAuditUnlockReason))
            {
                journal.RequiresReAudit = true;
            }

            journal.VoucherDate = dto.VoucherDate;
            journal.Narration = dto.Narration;
            journal.InstrumentType = dto.InstrumentType;
            journal.InstrumentNo = dto.InstrumentNo;
            journal.InstrumentDate = dto.InstrumentDate.HasValue ? DateTime.SpecifyKind(dto.InstrumentDate.Value, DateTimeKind.Utc) : null;
            journal.FinancialYearId = dto.FinancialYearId;
            journal.VoucherType = dto.VoucherType;
            journal.UpdatedBy = username;
            journal.UpdatedAt = DateTime.UtcNow;

            _dbContext.JournalLines.RemoveRange(journal.Lines!);
            journal.Lines = dto.Lines.Select(l => new JournalLine
            {
                AccountId = l.AccountId,
                InvoiceId = l.InvoiceId,
                Debit = l.Debit,
                Credit = l.Credit,
                Remarks = l.Remarks
            }).ToList();

            await _dbContext.SaveChangesAsync();
            return MapToResponse(journal);
        }

        public async Task<VoucherResponseDto> ReverseVoucherAsync(int id, string reason, DateTime? reversalDateDto, int companyId, string username)
        {
            if (string.IsNullOrWhiteSpace(reason))
                throw new ArgumentException("Reversal reason is required.", nameof(reason));

            var ownsTransaction = _dbContext.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _dbContext.Database.BeginTransactionAsync() : null;
            try
            {
                var originalJournal = await _dbContext.Journals
                    .Include(j => j.Lines)
                    .FirstOrDefaultAsync(j => j.Id == id);

                if (originalJournal == null) 
                    throw new KeyNotFoundException("Voucher not found");
                if (originalJournal.CompanyId != companyId) 
                    throw new UnauthorizedAccessException("Cannot access voucher from another company");
                if (originalJournal.IsAudited)
                    throw new DocumentAuditedException("This voucher is audited and locked and cannot be reversed. Ask an Admin or SuperAdmin to unlock it first.");
                if (originalJournal.Status != JournalStatus.Posted)
                    throw new InvalidOperationException($"Only Posted vouchers can be reversed. Current status is {originalJournal.Status}.");
                if (originalJournal.IsAutoGenerated &&
                    (string.Equals(originalJournal.VoucherType, "Sales", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(originalJournal.VoucherType, "Purchase", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(originalJournal.VoucherType, "SalesReturn", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(originalJournal.VoucherType, "PurchaseReturn", StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidOperationException(
                        $"Auto-generated {originalJournal.VoucherType} voucher '{originalJournal.VoucherNo}' cannot be reversed directly. Cancel the source invoice instead.");
                }

                // Concurrency & existence check: has it already been reversed?
                bool alreadyReversed = await _dbContext.Journals.AnyAsync(j => j.ReversedJournalId == originalJournal.Id);
                if (alreadyReversed || originalJournal.Status == JournalStatus.Reversed)
                    throw new InvalidOperationException("Voucher has already been reversed.");

                // Period lock & FY checks on the ORIGINAL voucher
                bool isOriginalClosed = false;
                var fy = await _dbContext.FinancialYears.FindAsync(originalJournal.FinancialYearId);
                if (fy == null || fy.IsClosed)
                {
                    isOriginalClosed = true;
                }
                else
                {
                    try
                    {
                        await _periodLockService.ValidateVoucherDateAsync(companyId, originalJournal.VoucherDate);
                        await DocumentAuditAndNumberHelper.EnsureGstPeriodOpenAsync(_dbContext, companyId, originalJournal.VoucherDate, "reverse a voucher in its original date");
                    }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is BusinessException)
                    {
                        isOriginalClosed = true;
                    }
                }

                int reversalFyId = originalJournal.FinancialYearId;
                DateTime reversalDate = originalJournal.VoucherDate;

                if (isOriginalClosed)
                {
                    if (!reversalDateDto.HasValue)
                        throw new InvalidOperationException("The original voucher belongs to a closed accounting period or Financial Year. A valid ReversalDate in an open period must be provided.");

                    reversalDate = reversalDateDto.Value;
                    await _periodLockService.ValidateVoucherDateAsync(companyId, reversalDate);
                    await DocumentAuditAndNumberHelper.EnsureGstPeriodOpenAsync(_dbContext, companyId, reversalDate, "post a reversal");
                    
                    var currentFy = await _dbContext.FinancialYears.FirstOrDefaultAsync(f => f.CompanyId == companyId && reversalDate.Date >= f.StartDate.Date && reversalDate.Date <= f.EndDate.Date);
                    if (currentFy == null || currentFy.IsClosed)
                        throw new InvalidOperationException("The provided ReversalDate does not fall within an open Financial Year.");
                        
                    reversalFyId = currentFy.Id;
                }

                // Generate new document number for the reversal journal
                string documentType = originalJournal.VoucherType switch
                {
                    "Payment" => DocumentTypes.Payment,
                    "Receipt" => DocumentTypes.Receipt,
                    "Contra" => DocumentTypes.Contra,
                    "CreditNote" => DocumentTypes.CreditNote,
                    "DebitNote" => DocumentTypes.DebitNote,
                    _ => DocumentTypes.Journal
                };
                string reversalVoucherNo = await _sequenceService.GetNextDocumentNumberAsync(companyId, reversalFyId, documentType);

                var reversalJournal = new Journal
                {
                    CompanyId = companyId,
                    FinancialYearId = reversalFyId,
                    VoucherDate = reversalDate,
                    VoucherType = originalJournal.VoucherType,
                    VoucherNo = reversalVoucherNo,
                    Narration = $"Reversal of {originalJournal.VoucherNo}. Reason: {reason}",
                    ReversalReason = reason,
                    IsAutoGenerated = true,
                    IsOpening = false,
                    IsReversal = true,
                    ReversedJournalId = originalJournal.Id,
                    CreatedBy = username,
                    CreatedAt = DateTime.UtcNow,
                    Status = JournalStatus.Posted,
                    Lines = originalJournal.Lines!.Select(l => new JournalLine
                    {
                        AccountId = l.AccountId,
                        InvoiceId = l.InvoiceId,
                        Debit = l.Credit,
                        Credit = l.Debit,
                        Remarks = $"Reversal of line {l.Id}"
                    }).ToList()
                };

                originalJournal.Status = JournalStatus.Reversed;
                originalJournal.UpdatedBy = username;
                originalJournal.UpdatedAt = DateTime.UtcNow;

                _dbContext.Journals.Add(reversalJournal);
                await _dbContext.SaveChangesAsync();

                if (transaction != null)
                {
                    await transaction.CommitAsync();
                }

                return MapToResponse(reversalJournal);
            }
            catch
            {
                if (transaction != null)
                {
                    await transaction.RollbackAsync();
                }
                throw;
            }
        }

        public async Task<VoucherResponseDto> AmendVoucherAsync(int id, VoucherCreateUpdateDto dto, int companyId, string username)
        {
            dto.CompanyId = companyId;

            var ownsTransaction = _dbContext.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _dbContext.Database.BeginTransactionAsync() : null;
            try
            {
                var existing = await _dbContext.Journals.AsNoTracking().FirstOrDefaultAsync(j => j.Id == id);
                if (existing == null) throw new KeyNotFoundException("Voucher not found");
                if (existing.CompanyId != companyId) throw new UnauthorizedAccessException("Cannot access voucher from another company");
                if (existing.IsAudited)
                    throw new DocumentAuditedException("This voucher is audited and locked and cannot be amended. Ask an Admin or SuperAdmin to unlock it first.");
                if (existing.IsAutoGenerated)
                    throw new BusinessException("Auto-generated invoice vouchers cannot be amended directly. Please edit the linked Invoice instead.", "AUTO_JOURNAL_LINKED_TO_INVOICE", 409);

                await DocumentAuditAndNumberHelper.EnsureGstPeriodOpenAsync(_dbContext, companyId, dto.VoucherDate, "amend a voucher");
                await ReverseVoucherAsync(id, "Edited by user", dto.VoucherDate, companyId, username);
                var created = await CreateVoucherAsync(dto, username);
                var posted = await PostVoucherAsync(created.Id, companyId, username);

                if (!string.IsNullOrWhiteSpace(existing.LastAuditUnlockReason))
                {
                    var postedEntity = await _dbContext.Journals.FirstOrDefaultAsync(j => j.Id == posted.Id);
                    if (postedEntity != null)
                    {
                        postedEntity.RequiresReAudit = true;
                        postedEntity.LastAuditUnlockReason = existing.LastAuditUnlockReason;
                        await _dbContext.SaveChangesAsync();
                        posted = MapToResponse(postedEntity);
                    }
                }

                if (transaction != null)
                {
                    await transaction.CommitAsync();
                }

                return posted;
            }
            catch
            {
                if (transaction != null)
                {
                    await transaction.RollbackAsync();
                }
                throw;
            }
        }

        public async Task DeleteVoucherAsync(int id, int? companyId)
        {
            var journal = await _dbContext.Journals.FirstOrDefaultAsync(j => j.Id == id);
            if (journal == null) throw new KeyNotFoundException("Voucher not found");
            if (journal.CompanyId != companyId) throw new UnauthorizedAccessException("Cannot access voucher from another company");
            if (journal.IsAudited)
                throw new DocumentAuditedException("This voucher is audited and locked and cannot be deleted. Ask an Admin or SuperAdmin to unlock it first.");

            if (journal.Status != JournalStatus.Draft)
            {
                throw new NotSupportedException("Deleting a posted or reversed voucher is not permitted. Please use the reversal mechanism.");
            }

            _dbContext.Journals.Remove(journal);
            await _dbContext.SaveChangesAsync();
        }

        public async Task<IEnumerable<VoucherResponseDto>> GetVouchersAsync(
            int companyId,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            string? voucherType = null,
            JournalStatus? status = null,
            bool summaryOnly = false,
            bool excludeInvoiceJournals = false)
        {
            var query = _dbContext.Journals
                .AsNoTracking()
                .Where(j => j.CompanyId == companyId);

            if (excludeInvoiceJournals)
                query = query.Where(j => j.VoucherType != "Sales" && j.VoucherType != "Purchase");
            if (fromDate.HasValue)
                query = query.Where(j => j.VoucherDate >= fromDate.Value);
            if (toDate.HasValue)
                query = query.Where(j => j.VoucherDate <= toDate.Value);
            if (!string.IsNullOrWhiteSpace(voucherType))
                query = query.Where(j => j.VoucherType == voucherType);
            if (status.HasValue)
                query = query.Where(j => j.Status == status.Value);

            var orderedQuery = query
                .OrderByDescending(j => j.VoucherDate)
                .ThenByDescending(j => j.Id);

            if (summaryOnly)
            {
                return await orderedQuery
                    .Select(j => new VoucherResponseDto
                    {
                        Id = j.Id,
                        CompanyId = j.CompanyId,
                        FinancialYearId = j.FinancialYearId,
                        VoucherDate = j.VoucherDate,
                        VoucherType = j.VoucherType,
                        VoucherNo = j.VoucherNo,
                        Narration = j.Narration,
                        IsAutoGenerated = j.IsAutoGenerated,
                        InstrumentType = j.InstrumentType,
                        InstrumentNo = j.InstrumentNo,
                        InstrumentDate = j.InstrumentDate,
                        ClearingDate = j.ClearingDate,
                        IsReconciled = j.IsReconciled,
                        CreatedBy = j.CreatedBy ?? string.Empty,
                        IsAudited = j.IsAudited,
                        AuditedBy = j.AuditedBy,
                        AuditedAt = j.AuditedAt,
                        LastAuditUnlockReason = j.LastAuditUnlockReason,
                        RequiresReAudit = j.RequiresReAudit,
                        Status = j.Status.ToString(),
                        TotalAmount = j.Lines!.Sum(l => (decimal?)l.Debit) ?? 0m,
                        Lines = new List<VoucherLineDto>()
                    })
                    .ToListAsync();
            }

            var journals = await orderedQuery
                .AsSplitQuery()
                .Include(j => j.Lines)
                .ToListAsync();

            return journals.Select(MapToResponse).ToList();
        }

        public async Task<VoucherResponseDto> GetVoucherAsync(int id, int companyId)
        {
            var journal = await _dbContext.Journals.Include(j => j.Lines).FirstOrDefaultAsync(j => j.Id == id);
            if (journal == null) throw new KeyNotFoundException("Voucher not found");
            if (journal.CompanyId != companyId) throw new UnauthorizedAccessException("Cannot access voucher from another company");
            
            return MapToResponse(journal);
        }

        public async Task<AuditActionResultDto> AuditVoucherAsync(int id, int companyId, string username, string role)
        {
            var ownsTransaction = _dbContext.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _dbContext.Database.BeginTransactionAsync() : null;
            try
            {
                var journal = await _dbContext.Journals.FirstOrDefaultAsync(j => j.Id == id && j.CompanyId == companyId);
                if (journal == null)
                    throw new KeyNotFoundException("Voucher not found.");

                if (journal.IsAutoGenerated)
                    throw new BusinessException("Auto-generated invoice vouchers must be audited from the linked Invoice.", "AUTO_JOURNAL_LINKED_TO_INVOICE", 409);

                DocumentAuditAndNumberHelper.EnsureCanAudit(role, journal.CreatedBy, username);

                if (!journal.IsAudited)
                {
                    journal.IsAudited = true;
                    journal.AuditedBy = username.Trim();
                    journal.AuditedAt = DateTime.UtcNow;
                    journal.RequiresReAudit = false;

                    DocumentAuditAndNumberHelper.AddAuditLog(
                        _dbContext, companyId, username, "VoucherAudited", "Journal", journal.Id,
                        new { IsAudited = false, journal.VoucherNo },
                        new { IsAudited = true, journal.AuditedBy, journal.AuditedAt, journal.VoucherNo });

                    await _dbContext.SaveChangesAsync();
                }

                if (transaction != null) await transaction.CommitAsync();

                return new AuditActionResultDto
                {
                    Id = journal.Id,
                    IsAudited = journal.IsAudited,
                    AuditedBy = journal.AuditedBy,
                    AuditedAt = journal.AuditedAt,
                    LastAuditUnlockReason = journal.LastAuditUnlockReason,
                    RequiresReAudit = journal.RequiresReAudit
                };
            }
            catch
            {
                if (transaction != null) await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<AuditActionResultDto> UnlockVoucherAuditAsync(int id, int companyId, string reason, string username)
        {
            var normalizedReason = DocumentAuditAndNumberHelper.ValidateUnlockReason(reason, "Unlock");
            var ownsTransaction = _dbContext.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _dbContext.Database.BeginTransactionAsync() : null;
            try
            {
                var journal = await _dbContext.Journals.FirstOrDefaultAsync(j => j.Id == id && j.CompanyId == companyId);
                if (journal == null)
                    throw new KeyNotFoundException("Voucher not found.");

                if (journal.IsAutoGenerated)
                    throw new BusinessException("Auto-generated invoice vouchers must be unlocked from the linked Invoice.", "AUTO_JOURNAL_LINKED_TO_INVOICE", 409);

                if (journal.IsAudited)
                {
                    var oldAuditedBy = journal.AuditedBy;
                    journal.IsAudited = false;
                    journal.AuditedBy = null;
                    journal.AuditedAt = null;
                    journal.LastAuditUnlockReason = normalizedReason;

                    DocumentAuditAndNumberHelper.AddAuditLog(
                        _dbContext, companyId, username, "VoucherAuditUnlocked", "Journal", journal.Id,
                        new { IsAudited = true, AuditedBy = oldAuditedBy, journal.VoucherNo },
                        new { IsAudited = false, UnlockReason = normalizedReason, journal.VoucherNo });

                    await _dbContext.SaveChangesAsync();
                }

                if (transaction != null) await transaction.CommitAsync();

                return new AuditActionResultDto
                {
                    Id = journal.Id,
                    IsAudited = journal.IsAudited,
                    AuditedBy = journal.AuditedBy,
                    AuditedAt = journal.AuditedAt,
                    LastAuditUnlockReason = journal.LastAuditUnlockReason,
                    RequiresReAudit = journal.RequiresReAudit
                };
            }
            catch
            {
                if (transaction != null) await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<string> RenumberVoucherAsync(int id, int companyId, string newNumber, string? reason, string username)
        {
            var normalizedNo = DocumentAuditAndNumberHelper.ValidateAndNormalizeDocumentNumber(newNumber, "Voucher number", disallowDraft: true);
            var normalizedReason = string.IsNullOrWhiteSpace(reason) ? "Admin controlled renumber" : reason.Trim();

            var ownsTransaction = _dbContext.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _dbContext.Database.BeginTransactionAsync() : null;
            try
            {
                var journal = await _dbContext.Journals.FirstOrDefaultAsync(j => j.Id == id && j.CompanyId == companyId);
                if (journal == null)
                    throw new KeyNotFoundException("Voucher not found.");
                if (journal.IsAudited)
                    throw new DocumentAuditedException("This voucher is audited and locked. Unlock audit before renumbering.");
                if (journal.IsAutoGenerated)
                    throw new BusinessException("Auto-generated invoice vouchers must be renumbered from the linked Invoice.", "AUTO_JOURNAL_LINKED_TO_INVOICE", 409);
                if (journal.Status == JournalStatus.Reversed)
                    throw new InvalidOperationException("Cannot renumber a reversed voucher.");

                var fy = await _dbContext.FinancialYears.AsNoTracking().FirstOrDefaultAsync(f => f.Id == journal.FinancialYearId);
                if (fy != null && fy.IsClosed)
                    throw new InvalidOperationException("Cannot renumber a voucher in a closed Financial Year.");

                await _periodLockService.ValidateVoucherDateAsync(companyId, journal.VoucherDate);
                await DocumentAuditAndNumberHelper.EnsureGstPeriodOpenAsync(_dbContext, companyId, journal.VoucherDate, "renumber a voucher");

                if (string.Equals(journal.VoucherNo, normalizedNo, StringComparison.Ordinal))
                {
                    if (transaction != null) await transaction.CommitAsync();
                    return journal.VoucherNo;
                }

                bool duplicateNo = await _dbContext.Journals.AnyAsync(j =>
                    j.CompanyId == companyId &&
                    j.FinancialYearId == journal.FinancialYearId &&
                    j.Status != JournalStatus.Reversed &&
                    j.VoucherNo == normalizedNo &&
                    j.Id != id);
                if (duplicateNo)
                    throw new DuplicateDocumentNumberException($"Voucher number '{normalizedNo}' already exists in this financial year.");

                var oldNo = journal.VoucherNo;
                if (journal.Status == JournalStatus.Posted && _dbContext.Database.IsRelational())
                {
                    await _dbContext.Journals
                        .Where(j => j.Id == journal.Id)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(j => j.VoucherNo, normalizedNo)
                            .SetProperty(j => j.UpdatedBy, username)
                            .SetProperty(j => j.UpdatedAt, DateTime.UtcNow));
                }
                else
                {
                    journal.VoucherNo = normalizedNo;
                    journal.UpdatedBy = username;
                    journal.UpdatedAt = DateTime.UtcNow;
                }

                DocumentAuditAndNumberHelper.AddAuditLog(
                    _dbContext, companyId, username, "VoucherRenumbered", "Journal", journal.Id,
                    new { VoucherNo = oldNo },
                    new { VoucherNo = normalizedNo, Reason = normalizedReason });

                await _dbContext.SaveChangesAsync();
                if (transaction != null) await transaction.CommitAsync();

                return normalizedNo;
            }
            catch
            {
                if (transaction != null) await transaction.RollbackAsync();
                throw;
            }
        }
    }
}

