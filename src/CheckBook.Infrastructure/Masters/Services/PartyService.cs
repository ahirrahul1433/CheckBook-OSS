using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Security;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Accounting;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CheckBook.Infrastructure.Masters.Services
{
    public class PartyService : IPartyService
    {
        private readonly ApplicationDbContext _context;
        private readonly IOpeningBalancePostingService _openingBalancePostingService;

        public PartyService(
            ApplicationDbContext context,
            IOpeningBalancePostingService? openingBalancePostingService = null)
        {
            _context = context;
            _openingBalancePostingService = openingBalancePostingService ?? new OpeningBalancePostingService(context);
        }

        public async Task<IEnumerable<PartyDto>> GetPartiesAsync(int companyId)
        {
            // SyncStandaloneGlAccountsToParties: mirror user-created/imported GL Accounts into Account Master
            var linkedAccountIds = await _context.Parties
                .IgnoreQueryFilters()
                .Where(p => p.CompanyId == companyId && p.AccountId > 0)
                .Select(p => p.AccountId)
                .ToListAsync();

            var unlinkedGlAccounts = await _context.Accounts
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId && a.IsActive && !a.IsSystem && !linkedAccountIds.Contains(a.Id))
                .ToListAsync();

            if (unlinkedGlAccounts.Count > 0)
            {
                foreach (var acc in unlinkedGlAccounts)
                {
                    _context.Parties.Add(new Party
                    {
                        CompanyId = companyId,
                        AccountId = acc.Id,
                        PartyName = acc.AccountName,
                        PartyType = "Account",
                        AccountGroup = acc.AccountGroup,
                        OpeningBalance = acc.OpeningBalance,
                        OpeningBalanceType = string.IsNullOrWhiteSpace(acc.OpeningBalanceType) ? "Dr" : acc.OpeningBalanceType,
                        RegistrationType = CheckBook.Domain.Taxation.RegistrationType.Unregistered,
                        IsActive = true,
                        CreatedAt = acc.CreatedAt,
                        CreatedBy = acc.CreatedBy ?? "System"
                    });
                }
                await _context.SaveChangesAsync();
            }

            var parties = await _context.Parties
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .Select(p => new PartyDto
                {
                    Id = p.Id,
                    CompanyId = p.CompanyId,
                    AccountId = p.AccountId,
                    PartyName = p.PartyName,
                    PartyType = p.PartyType,
                    MobileNo = p.MobileNo,
                    GSTIN = p.GSTIN,
                    RegistrationType = p.RegistrationType,
                    CreditLimit = p.CreditLimit,
                    CreditDays = p.CreditDays,
                    OpeningBalance = p.OpeningBalance,
                    City = p.City,
                    Email = p.Email,
                    Address = p.Address,
                    ContactPerson = p.ContactPerson,
                    State = p.State,
                    StateCode = p.StateCode,
                    Pincode = p.Pincode,
                    PAN = p.PAN,
                    Area = p.Area,
                    AccountGroup = p.AccountGroup,
                    OpeningBalanceType = p.OpeningBalanceType
                })
                .ToListAsync();

            var fyStart = await _context.FinancialYears
                .AsNoTracking()
                .Where(f => f.CompanyId == companyId && !f.IsClosed)
                .OrderByDescending(f => f.IsCurrent)
                .ThenByDescending(f => f.StartDate)
                .Select(f => (DateTime?)f.StartDate)
                .FirstOrDefaultAsync();

            var postedObJournals = await _context.Journals
                .AsNoTracking()
                .Where(j => j.CompanyId == companyId &&
                            j.IsOpening &&
                            j.Status == JournalStatus.Posted &&
                            !j.IsReversal &&
                            (j.VoucherNo.StartsWith("OB-PTY-") || j.VoucherNo.StartsWith("OB-ACC-")))
                .OrderByDescending(j => j.Id)
                .Select(j => new { j.VoucherNo, j.VoucherDate })
                .ToListAsync();

            var obDateByPartyId = new Dictionary<int, DateTime>();
            var obDateByAccountId = new Dictionary<int, DateTime>();
            foreach (var j in postedObJournals)
            {
                var isAccOb = j.VoucherNo.StartsWith("OB-ACC-");
                var suffix = j.VoucherNo[(isAccOb ? "OB-ACC-" : "OB-PTY-").Length..];
                var dashIdx = suffix.IndexOf('-');
                var idToken = dashIdx >= 0 ? suffix[..dashIdx] : suffix;
                if (int.TryParse(idToken, out var entityId))
                {
                    if (!fyStart.HasValue || j.VoucherDate.Date != fyStart.Value.Date)
                    {
                        var utcDate = DateTime.SpecifyKind(j.VoucherDate.Date, DateTimeKind.Utc);
                        if (isAccOb)
                        {
                            if (!obDateByAccountId.ContainsKey(entityId)) obDateByAccountId[entityId] = utcDate;
                        }
                        else
                        {
                            if (!obDateByPartyId.ContainsKey(entityId)) obDateByPartyId[entityId] = utcDate;
                        }
                    }
                }
            }

            foreach (var p in parties)
            {
                if (obDateByPartyId.TryGetValue(p.Id, out var obDate))
                {
                    p.OpeningBalanceDate = obDate;
                }
                else if (p.AccountId > 0 && obDateByAccountId.TryGetValue(p.AccountId, out var accObDate))
                {
                    p.OpeningBalanceDate = accObDate;
                }
            }

            return parties;
        }

        public async Task<PartyDto?> GetPartyAsync(int id)
        {
            var party = await _context.Parties.FindAsync(id);
            if (party == null || !party.IsActive)
                return null;

            DateTime? customObDate = null;
            if (party.CompanyId.HasValue)
            {
                var companyId = party.CompanyId.Value;
                // GetPartyAsyncGlObPrefix: use OB-ACC for GL accounts and OB-PTY for parties
                var baseVoucherNo = string.Equals(party.PartyType, "Account", StringComparison.OrdinalIgnoreCase) && party.AccountId > 0
                    ? $"OB-ACC-{party.AccountId}"
                    : $"OB-PTY-{party.Id}";
                var prefix = $"{baseVoucherNo}-";
                var fyStart = await _context.FinancialYears
                    .AsNoTracking()
                    .Where(f => f.CompanyId == companyId && !f.IsClosed)
                    .OrderByDescending(f => f.IsCurrent)
                    .ThenByDescending(f => f.StartDate)
                    .Select(f => (DateTime?)f.StartDate)
                    .FirstOrDefaultAsync();

                var obJournalDate = await _context.Journals
                    .AsNoTracking()
                    .Where(j => j.CompanyId == companyId &&
                                j.IsOpening &&
                                j.Status == JournalStatus.Posted &&
                                !j.IsReversal &&
                                (j.VoucherNo == baseVoucherNo || j.VoucherNo.StartsWith(prefix)))
                    .OrderByDescending(j => j.Id)
                    .Select(j => (DateTime?)j.VoucherDate)
                    .FirstOrDefaultAsync();

                if (obJournalDate.HasValue &&
                    (!fyStart.HasValue || obJournalDate.Value.Date != fyStart.Value.Date))
                {
                    customObDate = DateTime.SpecifyKind(obJournalDate.Value.Date, DateTimeKind.Utc);
                }
            }

            return new PartyDto
            {
                Id = party.Id,
                CompanyId = party.CompanyId.GetValueOrDefault(),
                AccountId = party.AccountId,
                PartyName = party.PartyName,
                PartyType = party.PartyType,
                MobileNo = party.MobileNo,
                GSTIN = party.GSTIN,
                RegistrationType = party.RegistrationType,
                CreditLimit = party.CreditLimit,
                CreditDays = party.CreditDays,
                OpeningBalance = party.OpeningBalance,
                City = party.City,
                Email = party.Email,
                Address = party.Address,
                ContactPerson = party.ContactPerson,
                State = party.State,
                StateCode = party.StateCode,
                Pincode = party.Pincode,
                PAN = party.PAN,
                Area = party.Area,
                AccountGroup = party.AccountGroup,
                OpeningBalanceType = party.OpeningBalanceType,
                OpeningBalanceDate = customObDate
            };
        }

        public async Task<PartyBalanceDto?> GetPartyBalanceAsync(int id, int companyId)
        {
            var party = await _context.Parties
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId && p.IsActive);
            if (party == null)
                return null;

            var totals = await _context.JournalLines
                .Where(jl => jl.Journal != null &&
                             jl.Journal.CompanyId == companyId &&
                             (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed) &&
                             jl.AccountId == party.AccountId)
                .GroupBy(jl => jl.AccountId)
                .Select(g => new
                {
                    Debit = g.Sum(x => (decimal?)x.Debit) ?? 0m,
                    Credit = g.Sum(x => (decimal?)x.Credit) ?? 0m
                })
                .FirstOrDefaultAsync();

            decimal net = (totals?.Debit ?? 0m) - (totals?.Credit ?? 0m);
            return new PartyBalanceDto
            {
                PartyId = party.Id,
                AccountId = party.AccountId,
                ClosingBalance = Math.Abs(net),
                BalanceType = net >= 0m ? "DB" : "CR",
                City = party.City
            };
        }

        public async Task<PartyBalanceDto> GetPartyBalanceBeforeInvoiceAsync(
            int partyId,
            int invoiceId,
            int companyId,
            CancellationToken ct = default)
        {
            var party = await _context.Parties
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    p => p.Id == partyId && p.CompanyId == companyId && p.IsActive,
                    ct);
            if (party == null)
                throw new BusinessException("Party not found.", "PARTY_NOT_FOUND", 404);

            var invoice = await _context.Invoices
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    i => i.Id == invoiceId && i.CompanyId == companyId && i.PartyId == partyId,
                    ct);
            if (invoice == null)
                throw new BusinessException("Invoice not found for this party.", "INVOICE_NOT_FOUND", 404);

            Journal? invoiceJournal = null;
            if (invoice.JournalId.HasValue)
            {
                invoiceJournal = await _context.Journals
                    .AsNoTracking()
                    .FirstOrDefaultAsync(
                        j => j.Id == invoice.JournalId.Value && j.CompanyId == companyId,
                        ct);
            }

            IQueryable<JournalLine> query = _context.JournalLines
                .Where(jl => jl.Journal != null &&
                             jl.Journal.CompanyId == companyId &&
                             (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed) &&
                             jl.AccountId == party.AccountId);

            if (invoiceJournal != null)
            {
                var cutoffDate = invoiceJournal.VoucherDate;
                var cutoffJournalId = invoiceJournal.Id;
                query = query.Where(jl =>
                    jl.Journal!.VoucherDate < cutoffDate ||
                    (jl.Journal!.VoucherDate == cutoffDate && jl.Journal!.Id < cutoffJournalId));
            }
            else
            {
                var cutoffDate = invoice.InvoiceDate;
                var excludedJournalId = invoice.JournalId;
                query = query.Where(jl =>
                    jl.Journal!.VoucherDate <= cutoffDate &&
                    (!excludedJournalId.HasValue || jl.Journal!.Id != excludedJournalId.Value));
            }

            var totals = await query
                .GroupBy(jl => jl.AccountId)
                .Select(g => new
                {
                    Debit = g.Sum(x => (decimal?)x.Debit) ?? 0m,
                    Credit = g.Sum(x => (decimal?)x.Credit) ?? 0m
                })
                .FirstOrDefaultAsync(ct);

            decimal net = (totals?.Debit ?? 0m) - (totals?.Credit ?? 0m);
            return new PartyBalanceDto
            {
                PartyId = party.Id,
                AccountId = party.AccountId,
                ClosingBalance = Math.Abs(net),
                BalanceType = net >= 0m ? "DB" : "CR",
                City = party.City
            };
        }

        public async Task<PartyDto> CreatePartyAsync(PartyCreateDto dto, string? username)
        {
            var trimmedName = (dto.PartyName ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmedName))
            {
                throw new BusinessException("Party name is required.");
            }
            if (dto.OpeningBalance < 0m)
            {
                throw new BusinessException("Opening balance cannot be negative. Enter a positive amount and choose Dr or Cr.");
            }

            bool duplicateParty = await _context.Parties
                .AnyAsync(p => p.CompanyId == dto.CompanyId &&
                               p.IsActive &&
                               p.PartyName.Trim().ToLower() == trimmedName.ToLower());
            if (duplicateParty)
            {
                throw new BusinessException($"Party '{trimmedName}' already exists.");
            }

            return await ExecuteInTransactionIfRelationalAsync(async () =>
            {
                var accountGroup = !string.IsNullOrWhiteSpace(dto.AccountGroup)
                    ? dto.AccountGroup.Trim()
                    : (dto.PartyType == "Supplier" ? "Sundry Creditors" : "Sundry Debtors");

                var matchedGroup = await _context.AccountGroups
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(g => g.CompanyId == dto.CompanyId && g.GroupName.ToLower() == accountGroup.ToLower());
                if (matchedGroup != null && !matchedGroup.IsActive)
                {
                    throw new BusinessException(
                        $"Account Group '{matchedGroup.GroupName}' is inactive and cannot be assigned to new parties. Reactivate it first.");
                }

                bool isSupplier = string.Equals(dto.PartyType, "Supplier", StringComparison.OrdinalIgnoreCase);
                var obType = !string.IsNullOrWhiteSpace(dto.OpeningBalanceType)
                    ? (string.Equals(dto.OpeningBalanceType, "Cr", StringComparison.OrdinalIgnoreCase) ? "Cr" : "Dr")
                    : (isSupplier ? "Cr" : "Dr");

                var party = new Party
                {
                    CompanyId = dto.CompanyId,
                    PartyName = trimmedName,
                    PartyType = dto.PartyType,
                    MobileNo = dto.MobileNo,
                    Email = dto.Email,
                    Address = dto.Address,
                    GSTIN = dto.GSTIN,
                    RegistrationType = dto.RegistrationType,
                    CreditLimit = dto.CreditLimit,
                    CreditDays = dto.CreditDays,
                    OpeningBalance = dto.OpeningBalance,
                    ContactPerson = dto.ContactPerson,
                    State = dto.State,
                    StateCode = dto.StateCode,
                    City = dto.City,
                    Pincode = dto.Pincode,
                    PAN = dto.PAN,
                    Area = dto.Area,
                    AccountGroup = accountGroup,
                    OpeningBalanceType = obType,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = username
                };

                var account = new Account
                {
                    CompanyId = dto.CompanyId,
                    AccountName = trimmedName,
                    AccountGroup = accountGroup,
                    OpeningBalance = dto.OpeningBalance,
                    OpeningBalanceType = obType,
                    Nature = obType == "Cr" ? AccountNature.Credit : AccountNature.Debit,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };

                _context.Accounts.Add(account);
                await _context.SaveChangesAsync();

                party.AccountId = account.Id;
                _context.Parties.Add(party);
                await _context.SaveChangesAsync();

                if (dto.OpeningBalance != 0m)
                {
                    await UpsertOpeningBalanceJournalAsync(party, dto.OpeningBalance, obType, username, dto.OpeningBalanceDate);
                }

                return new PartyDto
                {
                    Id = party.Id,
                    CompanyId = party.CompanyId.GetValueOrDefault(),
                    AccountId = party.AccountId,
                    PartyName = party.PartyName,
                    PartyType = party.PartyType,
                    MobileNo = party.MobileNo,
                    GSTIN = party.GSTIN,
                    RegistrationType = party.RegistrationType,
                    CreditLimit = party.CreditLimit,
                    CreditDays = party.CreditDays,
                    OpeningBalance = party.OpeningBalance,
                    City = party.City,
                    Email = party.Email,
                    Address = party.Address,
                    ContactPerson = party.ContactPerson,
                    State = party.State,
                    StateCode = party.StateCode,
                    Pincode = party.Pincode,
                    PAN = party.PAN,
                    Area = party.Area,
                    AccountGroup = party.AccountGroup,
                    OpeningBalanceType = party.OpeningBalanceType,
                    OpeningBalanceDate = dto.OpeningBalanceDate
                };
            });
        }

        public async Task UpdatePartyAsync(int id, PartyCreateDto dto, string? username)
        {
            var trimmedName = (dto.PartyName ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmedName))
            {
                throw new BusinessException("Party name is required.");
            }
            if (dto.OpeningBalance < 0m)
            {
                throw new BusinessException("Opening balance cannot be negative. Enter a positive amount and choose Dr or Cr.");
            }

            await ExecuteInTransactionIfRelationalAsync(async () =>
            {
                var party = await _context.Parties.FindAsync(id);
                if (party == null || !party.IsActive) return;

                bool duplicateParty = await _context.Parties
                    .AnyAsync(p => p.CompanyId == party.CompanyId &&
                                   p.IsActive &&
                                   p.Id != id &&
                                   p.PartyName.Trim().ToLower() == trimmedName.ToLower());
                if (duplicateParty)
                {
                    throw new BusinessException($"Party '{trimmedName}' already exists.");
                }

                var accountGroup = !string.IsNullOrWhiteSpace(dto.AccountGroup)
                    ? dto.AccountGroup.Trim()
                    : (string.IsNullOrWhiteSpace(party.AccountGroup)
                        ? (dto.PartyType == "Supplier" ? "Sundry Creditors" : "Sundry Debtors")
                        : party.AccountGroup);
                var obType = !string.IsNullOrWhiteSpace(dto.OpeningBalanceType)
                    ? (string.Equals(dto.OpeningBalanceType, "Cr", StringComparison.OrdinalIgnoreCase) ? "Cr" : "Dr")
                    : party.OpeningBalanceType;

                party.PartyName = trimmedName;
                party.PartyType = dto.PartyType;
                party.MobileNo = dto.MobileNo;
                party.Email = dto.Email;
                party.Address = dto.Address;
                party.GSTIN = dto.GSTIN;
                party.RegistrationType = dto.RegistrationType;
                party.CreditLimit = dto.CreditLimit;
                party.CreditDays = dto.CreditDays;
                party.OpeningBalance = dto.OpeningBalance;
                party.ContactPerson = dto.ContactPerson;
                party.State = dto.State;
                party.StateCode = dto.StateCode;
                party.City = dto.City;
                party.Pincode = dto.Pincode;
                party.PAN = dto.PAN;
                party.Area = dto.Area;
                party.AccountGroup = accountGroup;
                party.OpeningBalanceType = obType;
                party.UpdatedAt = DateTime.UtcNow;
                party.UpdatedBy = username;

                var account = await _context.Accounts.FindAsync(party.AccountId);
                if (account != null)
                {
                    account.AccountName = trimmedName;
                    account.AccountGroup = accountGroup;
                    account.OpeningBalance = dto.OpeningBalance;
                    account.OpeningBalanceType = obType;
                    account.Nature = string.Equals(obType, "Cr", StringComparison.OrdinalIgnoreCase)
                        ? AccountNature.Credit
                        : AccountNature.Debit;
                    account.UpdatedAt = DateTime.UtcNow;
                }

                await _context.SaveChangesAsync();
                await UpsertOpeningBalanceJournalAsync(party, dto.OpeningBalance, obType, username, dto.OpeningBalanceDate);
            });
        }

        private async Task ExecuteInTransactionIfRelationalAsync(Func<Task> operation)
        {
            await ExecuteInTransactionIfRelationalAsync(async () =>
            {
                await operation();
                return true;
            });
        }

        private async Task<T> ExecuteInTransactionIfRelationalAsync<T>(Func<Task<T>> operation)
        {
            if (!_context.Database.IsRelational() || _context.Database.CurrentTransaction != null)
            {
                return await operation();
            }

            var strategy = _context.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _context.Database.BeginTransactionAsync();
                try
                {
                    var result = await operation();
                    await transaction.CommitAsync();
                    return result;
                }
                catch
                {
                    await transaction.RollbackAsync();
                    throw;
                }
            });
        }

        private Task UpsertOpeningBalanceJournalAsync(
            Party party,
            decimal openingBalance,
            string? obType,
            string? username,
            DateTime? openingDate = null)
        {
            if (!party.CompanyId.HasValue)
                return Task.CompletedTask;

            var isSupplier = string.Equals(party.PartyType, "Supplier", StringComparison.OrdinalIgnoreCase);
            var nature = isSupplier ? AccountNature.Credit : AccountNature.Debit;

            return _openingBalancePostingService.SyncOpeningBalanceAsync(
                new OpeningBalancePostingRequest(
                    CompanyId: party.CompanyId.Value,
                    TargetAccountId: party.AccountId,
                    TargetName: party.PartyName,
                    AccountNature: nature,
                    // UpsertGlAccountObPrefix: update existing OB-ACC journal for GL accounts without duplicating
                    BaseVoucherNo: string.Equals(party.PartyType, "Account", StringComparison.OrdinalIgnoreCase) && party.AccountId > 0
                        ? $"OB-ACC-{party.AccountId}"
                        : $"OB-PTY-{party.Id}",
                    OpeningBalance: openingBalance,
                    OpeningBalanceType: obType,
                    OpeningDate: openingDate,
                    RequireExplicitOpeningDate: false,
                    Username: username,
                    ReversalReason: "Party opening balance updated"));
        }

        public async Task DeletePartyAsync(int id)
        {
            var party = await _context.Parties.FindAsync(id);
            if (party == null || !party.IsActive) return;

            party.IsActive = false;
            party.UpdatedAt = DateTime.UtcNow;
            
            var account = await _context.Accounts.FindAsync(party.AccountId);
            if (account != null) account.IsActive = false;

            await _context.SaveChangesAsync();
        }

        public async Task<BulkDeleteResultDto> BulkDeletePartiesAsync(
            IReadOnlyCollection<int> ids,
            int? companyId = null)
        {
            var distinctIds = (ids ?? Array.Empty<int>())
                .Where(id => id > 0)
                .Distinct()
                .ToList();
            if (distinctIds.Count == 0)
            {
                return new BulkDeleteResultDto();
            }

            var parties = await _context.Parties
                .Where(p => distinctIds.Contains(p.Id) &&
                            p.IsActive &&
                            (!companyId.HasValue || p.CompanyId == companyId.Value))
                .ToListAsync();

            var now = DateTime.UtcNow;
            var accountIds = parties
                .Where(p => p.AccountId > 0)
                .Select(p => p.AccountId)
                .Distinct()
                .ToList();

            var linkedAccounts = accountIds.Count == 0
                ? new List<Account>()
                : await _context.Accounts
                    .Where(a => accountIds.Contains(a.Id) && a.IsActive)
                    .ToListAsync();

            foreach (var party in parties)
            {
                party.IsActive = false;
                party.UpdatedAt = now;
            }

            foreach (var account in linkedAccounts)
            {
                account.IsActive = false;
                account.UpdatedAt = now;
            }

            if (parties.Count > 0 || linkedAccounts.Count > 0)
            {
                await _context.SaveChangesAsync();
            }

            return new BulkDeleteResultDto
            {
                DeletedCount = parties.Count,
                FailedCount = distinctIds.Count - parties.Count
            };
        }
    }
}
