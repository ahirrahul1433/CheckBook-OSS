using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Masters;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Masters.Services
{
    public sealed class AccountGroupInUseException(string groupName, string message)
        : BusinessException(message)
    {
        public string GroupName { get; } = groupName;
    }

    public class AccountService(
        ApplicationDbContext context,
        ISequenceService? sequenceService = null,
        IOpeningBalancePostingService? openingBalancePostingService = null) : IAccountService
    {
        private readonly ApplicationDbContext _context = context;
        private readonly ISequenceService? _sequenceService = sequenceService;
        private readonly IOpeningBalancePostingService _openingBalancePostingService =
            openingBalancePostingService ?? new OpeningBalancePostingService(context);

        // 17 Main Account Groups seeded for every company
        public static readonly (string Name, string Nature, string Parent)[] MainAccountGroups =
        [
            ("Sundry Debtors", "Asset", "Current Assets"),
            ("Sundry Creditors", "Liability", "Current Liabilities"),
            ("Cash-in-hand", "Asset", "Current Assets"),
            ("Bank Accounts", "Asset", "Current Assets"),
            ("Current Assets", "Asset", "Primary"),
            ("Current Liabilities", "Liability", "Primary"),
            ("Fixed Assets", "Asset", "Primary"),
            ("Loans (Liability)", "Liability", "Primary"),
            ("Capital Account", "Liability", "Primary"),
            ("Duties & Taxes", "Liability", "Current Liabilities"),
            ("Direct Incomes", "Income", "Primary"),
            ("Indirect Incomes", "Income", "Primary"),
            ("Direct Expenses", "Expense", "Primary"),
            ("Indirect Expenses", "Expense", "Primary"),
            ("Sales Accounts", "Income", "Direct Incomes"),
            ("Purchase Accounts", "Expense", "Direct Expenses"),
            ("Stock-in-hand", "Asset", "Current Assets"),
        ];

        // 2 Partnership/LLP-Only Account Groups
        public static readonly (string Name, string Nature, string Parent)[] PartnershipOnlyGroups =
        [
            ("Partner Drawings", "Liability", "Capital Account"),
            ("Partner Remuneration", "Expense", "Indirect Expenses"),
        ];

        public static bool IsPartnershipOnlyGroup(string? groupName) =>
            !string.IsNullOrWhiteSpace(groupName) &&
            PartnershipOnlyGroups.Any(g => string.Equals(g.Name, groupName.Trim(), StringComparison.OrdinalIgnoreCase));

        public async Task<IEnumerable<AccountDto>> GetAccountsAsync(int companyId)
        {
            return await _context.Accounts
                .Where(a => a.IsActive && a.CompanyId == companyId)
                .OrderBy(a => a.AccountGroup)
                .ThenBy(a => a.AccountName)
                .Select(a => new AccountDto
                {
                    Id = a.Id,
                    CompanyId = a.CompanyId,
                    ParentAccountId = a.ParentAccountId,
                    AccountCode = a.AccountCode,
                    AccountName = a.AccountName,
                    AccountGroup = a.AccountGroup,
                    IsSystem = a.IsSystem,
                    IsActive = a.IsActive,
                    OpeningBalance = a.OpeningBalance,
                    OpeningBalanceType = a.OpeningBalanceType,
                    Nature = a.Nature.ToString()
                })
                .ToListAsync();
        }

        public async Task<Account?> GetAccountByIdAsync(int id)
        {
            return await _context.Accounts.FindAsync(id);
        }

        public async Task CreateAccountAsync(Account account, DateTime? openingBalanceDate = null)
        {
            await ValidateGroupActiveForAssignmentAsync(account.CompanyId, account.AccountGroup);
            var trimmedName = (account.AccountName ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmedName))
            {
                throw new BusinessException("Account name is required.");
            }
            if (account.CompanyId.HasValue)
            {
                bool duplicateName = await _context.Accounts
                    .AnyAsync(a => a.CompanyId == account.CompanyId &&
                                   a.IsActive &&
                                   a.AccountName.Trim().ToLower() == trimmedName.ToLower());
                if (duplicateName)
                {
                    throw new BusinessException($"Account '{trimmedName}' already exists.");
                }
            }
            if (account.OpeningBalance < 0m)
            {
                throw new BusinessException("Opening balance cannot be negative. Use OpeningBalanceType (Dr/Cr) to indicate direction.");
            }
            account.AccountName = trimmedName;
            account.AccountCode = (account.AccountCode ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(account.AccountCode) && _sequenceService != null && account.CompanyId.HasValue)
            {
                var fyId = await _context.FinancialYears
                    .AsNoTracking()
                    .Where(f => f.CompanyId == account.CompanyId.Value && !f.IsClosed)
                    .OrderByDescending(f => f.IsCurrent)
                    .ThenByDescending(f => f.StartDate)
                    .Select(f => (int?)f.Id)
                    .FirstOrDefaultAsync();
                if (fyId.HasValue)
                {
                    account.AccountCode = await _sequenceService.GetNextDocumentNumberAsync(
                        account.CompanyId.Value,
                        fyId.Value,
                        DocumentTypes.AccountCode);
                }
            }
            if (!string.IsNullOrWhiteSpace(account.AccountCode) && account.CompanyId.HasValue)
            {
                bool duplicateCode = await _context.Accounts
                    .AnyAsync(a => a.CompanyId == account.CompanyId &&
                                   a.IsActive &&
                                   a.AccountCode.ToLower() == account.AccountCode.ToLower());
                if (duplicateCode)
                {
                    throw new DuplicateDocumentNumberException($"Account Code '{account.AccountCode}' already exists.");
                }
            }

            await ExecuteInTransactionIfRelationalAsync(async () =>
            {
                _context.Accounts.Add(account);
                await _context.SaveChangesAsync();

                if (account.CompanyId.HasValue && account.OpeningBalance > 0m)
                {
                    bool isPartyAccount = await _context.Parties
                        .IgnoreQueryFilters()
                        .AnyAsync(p => p.AccountId == account.Id);
                    if (!isPartyAccount)
                    {
                        await UpsertAccountOpeningBalanceJournalAsync(account, account.OpeningBalance, account.OpeningBalanceType, openingBalanceDate);
                    }
                }
            });
        }

        public async Task UpdateAccountAsync(Account existingAccount, AccountDto dto, DateTime? openingBalanceDate = null)
        {
            if (!string.Equals(existingAccount.AccountGroup, dto.AccountGroup, StringComparison.OrdinalIgnoreCase))
            {
                await ValidateGroupActiveForAssignmentAsync(existingAccount.CompanyId, dto.AccountGroup);
            }

            var trimmedName = (dto.AccountName ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmedName))
            {
                throw new BusinessException("Account name is required.");
            }
            if (existingAccount.CompanyId.HasValue)
            {
                bool duplicateName = await _context.Accounts
                    .AnyAsync(a => a.CompanyId == existingAccount.CompanyId &&
                                   a.IsActive &&
                                   a.Id != existingAccount.Id &&
                                   a.AccountName.Trim().ToLower() == trimmedName.ToLower());
                if (duplicateName)
                {
                    throw new BusinessException($"Account '{trimmedName}' already exists.");
                }
            }

            var updatedCode = (dto.AccountCode ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(updatedCode) && existingAccount.CompanyId.HasValue)
            {
                bool duplicateCode = await _context.Accounts
                    .AnyAsync(a => a.CompanyId == existingAccount.CompanyId &&
                                   a.IsActive &&
                                   a.Id != existingAccount.Id &&
                                   a.AccountCode.ToLower() == updatedCode.ToLower());
                if (duplicateCode)
                {
                    throw new DuplicateDocumentNumberException($"Account Code '{updatedCode}' already exists.");
                }
            }

            if (dto.OpeningBalance < 0m)
            {
                throw new BusinessException("Opening balance cannot be negative. Use OpeningBalanceType (Dr/Cr) to indicate direction.");
            }
            var normalizedNewObType = string.Equals(dto.OpeningBalanceType, "Cr", StringComparison.OrdinalIgnoreCase)
                ? "Cr"
                : "Dr";
            bool obChanged = existingAccount.OpeningBalance != dto.OpeningBalance ||
                             !string.Equals(existingAccount.OpeningBalanceType, normalizedNewObType, StringComparison.OrdinalIgnoreCase);

            await ExecuteInTransactionIfRelationalAsync(async () =>
            {
                existingAccount.AccountName = trimmedName;
                existingAccount.AccountCode = updatedCode;
                existingAccount.AccountGroup = dto.AccountGroup;
                existingAccount.IsSystem = dto.IsSystem;
                existingAccount.IsActive = dto.IsActive;
                if (obChanged)
                {
                    existingAccount.OpeningBalance = dto.OpeningBalance;
                    existingAccount.OpeningBalanceType = normalizedNewObType;
                }
                existingAccount.UpdatedAt = DateTime.UtcNow;

                await _context.SaveChangesAsync();

                if ((obChanged || openingBalanceDate.HasValue) && existingAccount.CompanyId.HasValue)
                {
                    bool isPartyAccount = await _context.Parties
                        .IgnoreQueryFilters()
                        .AnyAsync(p => p.AccountId == existingAccount.Id);
                    if (!isPartyAccount)
                    {
                        await UpsertAccountOpeningBalanceJournalAsync(existingAccount, existingAccount.OpeningBalance, existingAccount.OpeningBalanceType, openingBalanceDate);
                    }
                }
            });
        }

        private async Task ExecuteInTransactionIfRelationalAsync(Func<Task> action)
        {
            if (_context.Database.IsRelational() && _context.Database.CurrentTransaction == null)
            {
                var strategy = _context.Database.CreateExecutionStrategy();
                await strategy.ExecuteAsync(async () =>
                {
                    using var tx = await _context.Database.BeginTransactionAsync();
                    await action();
                    await tx.CommitAsync();
                });
            }
            else
            {
                await action();
            }
        }

        private Task UpsertAccountOpeningBalanceJournalAsync(
            Account account,
            decimal openingBalance,
            string? obType,
            DateTime? openingDate = null)
        {
            if (!account.CompanyId.HasValue)
                return Task.CompletedTask;

            return _openingBalancePostingService.SyncOpeningBalanceAsync(
                new OpeningBalancePostingRequest(
                    CompanyId: account.CompanyId.Value,
                    TargetAccountId: account.Id,
                    TargetName: account.AccountName,
                    AccountNature: account.Nature,
                    BaseVoucherNo: $"OB-ACC-{account.Id}",
                    OpeningBalance: openingBalance,
                    OpeningBalanceType: obType,
                    OpeningDate: openingDate,
                    RequireExplicitOpeningDate: false,
                    Username: account.UpdatedBy ?? account.CreatedBy,
                    ReversalReason: "Account opening balance updated"));
        }

        public async Task DeleteAccountAsync(Account account)
        {
            account.IsActive = false;
            account.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
        }

        private async Task ValidateGroupActiveForAssignmentAsync(int? companyId, string? groupName)
        {
            if (!companyId.HasValue || string.IsNullOrWhiteSpace(groupName)) return;
            var trimmed = groupName.Trim().ToLowerInvariant();
            var matched = await _context.AccountGroups
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(g => g.CompanyId == companyId.Value && g.GroupName.ToLower() == trimmed);
            if (matched != null && !matched.IsActive)
            {
                throw new BusinessException(
                    $"Account Group '{matched.GroupName}' is inactive and cannot be assigned to new accounts. Reactivate it first.");
            }
        }

        public Task SeedInitialAccountGroupsAsync(int companyId, string? businessType = null) =>
            SeedInitialGroupsForCompanyAsync(_context, companyId, businessType);

        public Task EnsurePartnershipGroupsIfEligibleAsync(int companyId, string? businessType) =>
            EnsurePartnershipGroupsForCompanyAsync(_context, companyId, businessType);

        /// <summary>
        /// Seeds the 17 main groups (+ 2 partnership groups for Partnership/LLP) ONLY if the company
        /// has not yet been seeded and currently has 0 AccountGroup rows. Never re-seeds deleted groups.
        /// </summary>
        public static async Task SeedInitialGroupsForCompanyAsync(
            ApplicationDbContext db,
            int companyId,
            string? businessType = null)
        {
            var company = await db.Companies.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == companyId);
            if (company != null && company.AccountGroupsSeeded)
                return;

            bool hasAnyRows = await db.AccountGroups
                .IgnoreQueryFilters()
                .AnyAsync(g => g.CompanyId == companyId);

            if (hasAnyRows)
            {
                if (company != null && !company.AccountGroupsSeeded)
                {
                    company.AccountGroupsSeeded = true;
                    await db.SaveChangesAsync();
                }
                return;
            }

            var effectiveType = string.IsNullOrWhiteSpace(businessType)
                ? (company?.BusinessType ?? CompanyBusinessTypes.Proprietorship)
                : businessType;

            var groupsToSeed = new List<(string Name, string Nature, string Parent)>(MainAccountGroups);
            if (CompanyBusinessTypes.IsPartnershipOrLlp(effectiveType))
            {
                groupsToSeed.AddRange(PartnershipOnlyGroups);
            }

            var now = DateTime.UtcNow;
            var entities = groupsToSeed.Select(g => new AccountGroup
            {
                CompanyId = companyId,
                GroupName = g.Name,
                Nature = g.Nature,
                ParentGroupName = g.Parent,
                IsSystem = true,
                IsActive = true,
                CreatedAt = now
            });

            db.AccountGroups.AddRange(entities);
            if (company != null)
            {
                company.AccountGroupsSeeded = true;
            }
            await db.SaveChangesAsync();
        }

        /// <summary>
        /// Adds the 2 Partnership-only groups if an existing company switches BusinessType to
        /// Partnership or LLP, without recreating any other deleted groups.
        /// </summary>
        public static async Task EnsurePartnershipGroupsForCompanyAsync(
            ApplicationDbContext db,
            int companyId,
            string? businessType)
        {
            if (!CompanyBusinessTypes.IsPartnershipOrLlp(businessType))
                return;

            var existingNames = (await db.AccountGroups
                .IgnoreQueryFilters()
                .Where(g => g.CompanyId == companyId)
                .Select(g => g.GroupName)
                .ToListAsync())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var now = DateTime.UtcNow;
            var toAdd = new List<AccountGroup>();
            foreach (var (name, nature, parent) in PartnershipOnlyGroups)
            {
                if (!existingNames.Contains(name))
                {
                    toAdd.Add(new AccountGroup
                    {
                        CompanyId = companyId,
                        GroupName = name,
                        Nature = nature,
                        ParentGroupName = parent,
                        IsSystem = true,
                        IsActive = true,
                        CreatedAt = now
                    });
                }
            }

            if (toAdd.Count > 0)
            {
                db.AccountGroups.AddRange(toAdd);
                await db.SaveChangesAsync();
            }
        }

        public async Task<IEnumerable<AccountGroupDto>> GetAccountGroupsAsync(int companyId, bool includeInactive = false)
        {
            await SeedInitialGroupsForCompanyAsync(_context, companyId);

            var company = await _context.Companies
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == companyId);
            bool allowPartnershipSystemGroups = CompanyBusinessTypes.IsPartnershipOrLlp(company?.BusinessType);

            var allGroups = await _context.AccountGroups
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(g => g.CompanyId == companyId)
                .OrderByDescending(g => g.IsSystem)
                .ThenBy(g => g.GroupName)
                .ToListAsync();

            var usageMap = await _context.Accounts
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId)
                .GroupBy(a => a.AccountGroup.ToLower())
                .Select(g => new { GroupLower = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.GroupLower, x => x.Count);

            var result = new List<AccountGroupDto>(allGroups.Count);
            foreach (var g in allGroups)
            {
                if (!includeInactive && !g.IsActive)
                    continue;

                usageMap.TryGetValue(g.GroupName.Trim().ToLowerInvariant(), out var count);

                // Gate unused default Partnership-only groups when company is not Partnership/LLP
                if (!allowPartnershipSystemGroups && g.IsSystem && IsPartnershipOnlyGroup(g.GroupName) && count == 0)
                    continue;

                result.Add(new AccountGroupDto
                {
                    Id = g.Id,
                    CompanyId = g.CompanyId,
                    GroupName = g.GroupName,
                    Nature = g.Nature,
                    ParentGroupName = g.ParentGroupName,
                    IsSystem = g.IsSystem,
                    IsActive = g.IsActive,
                    LinkedAccountCount = count
                });
            }

            return result;
        }

        public async Task<AccountGroupDto> CreateAccountGroupAsync(int companyId, AccountGroupCreateUpdateDto dto)
        {
            var groupName = dto.GroupName.Trim();
            if (string.IsNullOrWhiteSpace(groupName))
                throw new ValidationException("Group Name is required.");

            var company = await _context.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId);
            if (IsPartnershipOnlyGroup(groupName) && !CompanyBusinessTypes.IsPartnershipOrLlp(company?.BusinessType))
            {
                throw new BusinessException(
                    $"'{groupName}' is restricted to Partnership or LLP companies. Change Business Type in Company Settings first.");
            }

            bool exists = await _context.AccountGroups
                .IgnoreQueryFilters()
                .AnyAsync(g => g.CompanyId == companyId && g.GroupName.ToLower() == groupName.ToLower());
            if (exists)
                throw new BusinessException($"Account Group '{groupName}' already exists (check Inactive groups if previously deactivated).");

            var entity = new AccountGroup
            {
                CompanyId = companyId,
                GroupName = groupName,
                Nature = dto.Nature.Trim(),
                ParentGroupName = dto.ParentGroupName.Trim(),
                IsSystem = false,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            _context.AccountGroups.Add(entity);
            await _context.SaveChangesAsync();

            return MapGroupDto(entity, 0);
        }

        public async Task<AccountGroupDto?> UpdateAccountGroupAsync(int id, int companyId, AccountGroupCreateUpdateDto dto)
        {
            var entity = await _context.AccountGroups
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(g => g.Id == id && g.CompanyId == companyId);
            if (entity == null) return null;

            var newName = dto.GroupName.Trim();
            if (string.IsNullOrWhiteSpace(newName))
                throw new ValidationException("Group Name is required.");

            if (entity.IsSystem && !string.Equals(entity.GroupName, newName, StringComparison.OrdinalIgnoreCase))
                throw new BusinessException("System Account Groups cannot be renamed.");

            bool duplicate = await _context.AccountGroups
                .IgnoreQueryFilters()
                .AnyAsync(g => g.CompanyId == companyId && g.Id != id && g.GroupName.ToLower() == newName.ToLower());
            if (duplicate)
                throw new BusinessException($"Account Group '{newName}' already exists.");

            var oldName = entity.GroupName;
            entity.GroupName = newName;
            entity.Nature = dto.Nature.Trim();
            entity.ParentGroupName = dto.ParentGroupName.Trim();
            entity.UpdatedAt = DateTime.UtcNow;

            if (!string.Equals(oldName, newName, StringComparison.Ordinal))
            {
                var oldLower = oldName.ToLowerInvariant();
                var linkedAccounts = await _context.Accounts
                    .IgnoreQueryFilters()
                    .Where(a => a.CompanyId == companyId && a.AccountGroup.ToLower() == oldLower)
                    .ToListAsync();
                foreach (var acc in linkedAccounts)
                {
                    acc.AccountGroup = newName;
                    acc.UpdatedAt = DateTime.UtcNow;
                }
            }

            await _context.SaveChangesAsync();

            int linked = await _context.Accounts
                .IgnoreQueryFilters()
                .CountAsync(a => a.CompanyId == companyId && a.AccountGroup.ToLower() == entity.GroupName.ToLower());
            return MapGroupDto(entity, linked);
        }

        public async Task DeleteAccountGroupAsync(int id, int companyId)
        {
            var entity = await _context.AccountGroups
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(g => g.Id == id && g.CompanyId == companyId);
            if (entity == null)
                throw new KeyNotFoundException("Account Group not found.");

            var groupLower = entity.GroupName.Trim().ToLowerInvariant();

            bool hasAccounts = await _context.Accounts
                .IgnoreQueryFilters()
                .AnyAsync(a => a.CompanyId == companyId && a.AccountGroup.ToLower() == groupLower);

            bool hasTransactions = await _context.JournalLines
                .IgnoreQueryFilters()
                .AnyAsync(jl => jl.CompanyId == companyId &&
                                jl.Account != null &&
                                jl.Account.AccountGroup.ToLower() == groupLower);

            if (hasAccounts || hasTransactions)
            {
                throw new AccountGroupInUseException(
                    entity.GroupName,
                    $"Cannot hard delete Account Group '{entity.GroupName}' because it is linked to existing accounts or transactions. Deactivate it instead.");
            }

            // Ensure company stays marked seeded so deleting an unused group never auto-re-seeds on next GET
            var company = await _context.Companies.FirstOrDefaultAsync(c => c.Id == companyId);
            if (company != null && !company.AccountGroupsSeeded)
            {
                company.AccountGroupsSeeded = true;
            }

            _context.AccountGroups.Remove(entity);
            await _context.SaveChangesAsync();
        }

        public async Task<AccountGroupDto?> SetAccountGroupActiveAsync(int id, int companyId, bool isActive)
        {
            var entity = await _context.AccountGroups
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(g => g.Id == id && g.CompanyId == companyId);
            if (entity == null) return null;

            entity.IsActive = isActive;
            entity.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            int linked = await _context.Accounts
                .IgnoreQueryFilters()
                .CountAsync(a => a.CompanyId == companyId && a.AccountGroup.ToLower() == entity.GroupName.ToLower());
            return MapGroupDto(entity, linked);
        }

        private static AccountGroupDto MapGroupDto(AccountGroup entity, int linkedAccountCount) => new()
        {
            Id = entity.Id,
            CompanyId = entity.CompanyId,
            GroupName = entity.GroupName,
            Nature = entity.Nature,
            ParentGroupName = entity.ParentGroupName,
            IsSystem = entity.IsSystem,
            IsActive = entity.IsActive,
            LinkedAccountCount = linkedAccountCount
        };
    }
}
