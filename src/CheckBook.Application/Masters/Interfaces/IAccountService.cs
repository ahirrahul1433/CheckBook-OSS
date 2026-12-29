using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Accounting;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CheckBook.Application.Masters.DTOs;

namespace CheckBook.Application.Masters.Interfaces
{
    public interface IAccountService
    {
        Task<IEnumerable<AccountDto>> GetAccountsAsync(int companyId);
        Task<Account?> GetAccountByIdAsync(int id);
        Task CreateAccountAsync(Account account, DateTime? openingBalanceDate = null);
        Task UpdateAccountAsync(Account existingAccount, AccountDto dto, DateTime? openingBalanceDate = null);
        Task DeleteAccountAsync(Account account);

        Task<IEnumerable<AccountGroupDto>> GetAccountGroupsAsync(int companyId, bool includeInactive = false);
        Task<AccountGroupDto> CreateAccountGroupAsync(int companyId, AccountGroupCreateUpdateDto dto);
        Task<AccountGroupDto?> UpdateAccountGroupAsync(int id, int companyId, AccountGroupCreateUpdateDto dto);
        Task DeleteAccountGroupAsync(int id, int companyId);
        Task<AccountGroupDto?> SetAccountGroupActiveAsync(int id, int companyId, bool isActive);
        Task SeedInitialAccountGroupsAsync(int companyId, string? businessType = null);
        Task EnsurePartnershipGroupsIfEligibleAsync(int companyId, string? businessType);
    }
}
