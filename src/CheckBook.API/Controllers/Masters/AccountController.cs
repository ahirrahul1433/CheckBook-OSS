using CheckBook.API.Extensions;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Infrastructure.Masters.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Masters
{
    [Route("api/[controller]")]
    [Authorize(Policy = "RequireViewer")]
    [ApiController]
    public class AccountController(IAccountService accountService) : ControllerBase
    {
        private readonly IAccountService _accountService = accountService;

        [HttpGet]
        public async Task<ActionResult<IEnumerable<AccountDto>>> GetAccounts([FromQuery] int companyId)
        {
            if (companyId != User.GetCompanyId()) return Forbid();

            var accounts = await _accountService.GetAccountsAsync(companyId);

            return Ok(accounts);
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<AccountDto>> GetAccount(int id)
        {
            var account = await _accountService.GetAccountByIdAsync(id);

            if (account == null)
                return NotFound();

            if (account.CompanyId != User.GetCompanyId()) return Forbid();

            var dto = new AccountDto
            {
                Id = account.Id,
                AccountCode = account.AccountCode,
                AccountName = account.AccountName,
                AccountGroup = account.AccountGroup,
                IsSystem = account.IsSystem,
                IsActive = account.IsActive
            };

            return Ok(dto);
        }

        [HttpPost]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<AccountDto>> CreateAccount([FromBody] AccountCreateDto createDto)
        {
            var nature = Enum.TryParse<AccountNature>(createDto.Nature, true, out var parsedNature)
                ? parsedNature
                : AccountNature.Debit;

            var companyId = User.GetCompanyId();
            var account = new Account
            {
                CompanyId = companyId,
                ParentAccountId = createDto.ParentAccountId,
                AccountCode = (createDto.AccountCode ?? string.Empty).Trim(),
                AccountName = createDto.AccountName,
                AccountGroup = createDto.AccountGroup,
                Nature = nature,
                OpeningBalance = createDto.OpeningBalance,
                OpeningBalanceType = createDto.OpeningBalanceType,
                IsSystem = false,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            await _accountService.CreateAccountAsync(account, createDto.OpeningBalanceDate);

            var dto = new AccountDto
            {
                Id = account.Id,
                CompanyId = account.CompanyId,
                ParentAccountId = account.ParentAccountId,
                AccountCode = account.AccountCode,
                AccountName = account.AccountName,
                AccountGroup = account.AccountGroup,
                IsSystem = account.IsSystem,
                IsActive = account.IsActive,
                OpeningBalance = account.OpeningBalance,
                OpeningBalanceType = account.OpeningBalanceType,
                Nature = account.Nature.ToString()
            };

            return CreatedAtAction(nameof(GetAccount), new { id = account.Id, companyId = account.CompanyId }, dto);
        }

        [HttpPut("{id}")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> UpdateAccount(int id, [FromBody] AccountUpdateDto updateDto)
        {
            var existingAccount = await _accountService.GetAccountByIdAsync(id);
            if (existingAccount == null) return NotFound();

            if (existingAccount.CompanyId != User.GetCompanyId()) return Forbid();

            var dto = new AccountDto
            {
                Id = id,
                AccountCode = updateDto.AccountCode,
                AccountName = updateDto.AccountName,
                AccountGroup = updateDto.AccountGroup,
                IsActive = updateDto.IsActive,
                IsSystem = existingAccount.IsSystem,
                OpeningBalance = existingAccount.OpeningBalance,
                OpeningBalanceType = existingAccount.OpeningBalanceType
            };

            await _accountService.UpdateAccountAsync(existingAccount, dto, updateDto.OpeningBalanceDate);

            return NoContent();
        }

        [HttpDelete("{id}")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> DeleteAccount(int id)
        {
            var account = await _accountService.GetAccountByIdAsync(id);

            if (account == null)
                return NotFound();

            if (account.CompanyId != User.GetCompanyId()) return Forbid();

            if (account.IsSystem)
                return BadRequest("System accounts cannot be deleted.");

            await _accountService.DeleteAccountAsync(account);

            return NoContent();
        }

        [HttpGet("groups")]
        public async Task<ActionResult<IEnumerable<AccountGroupDto>>> GetAccountGroups([FromQuery] bool includeInactive = false)
        {
            var companyId = User.GetCompanyId();
            var groups = await _accountService.GetAccountGroupsAsync(companyId, includeInactive);
            return Ok(groups);
        }

        [HttpPost("groups")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<AccountGroupDto>> CreateAccountGroup([FromBody] AccountGroupCreateUpdateDto dto)
        {
            var companyId = User.GetCompanyId();
            var created = await _accountService.CreateAccountGroupAsync(companyId, dto);
            return Ok(created);
        }

        [HttpPut("groups/{id:int}")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> UpdateAccountGroup(int id, [FromBody] AccountGroupCreateUpdateDto dto)
        {
            var companyId = User.GetCompanyId();
            var updated = await _accountService.UpdateAccountGroupAsync(id, companyId, dto);
            if (updated == null) return NotFound();
            return Ok(updated);
        }

        [HttpDelete("groups/{id:int}")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> DeleteAccountGroup(int id)
        {
            var companyId = User.GetCompanyId();
            try
            {
                await _accountService.DeleteAccountGroupAsync(id, companyId);
                return NoContent();
            }
            catch (AccountGroupInUseException ex)
            {
                return Conflict(new
                {
                    message = ex.Message,
                    code = "GROUP_IN_USE",
                    canDeactivate = true,
                    groupId = id,
                    groupName = ex.GroupName
                });
            }
            catch (KeyNotFoundException)
            {
                return NotFound();
            }
        }

        [HttpPost("groups/{id:int}/deactivate")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<AccountGroupDto>> DeactivateAccountGroup(int id)
        {
            var companyId = User.GetCompanyId();
            var updated = await _accountService.SetAccountGroupActiveAsync(id, companyId, false);
            if (updated == null) return NotFound();
            return Ok(updated);
        }

        [HttpPost("groups/{id:int}/reactivate")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<AccountGroupDto>> ReactivateAccountGroup(int id)
        {
            var companyId = User.GetCompanyId();
            var updated = await _accountService.SetAccountGroupActiveAsync(id, companyId, true);
            if (updated == null) return NotFound();
            return Ok(updated);
        }
    }
}
