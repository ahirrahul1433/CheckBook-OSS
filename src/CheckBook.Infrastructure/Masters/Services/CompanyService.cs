using Microsoft.EntityFrameworkCore;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Security;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Accounting;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Inventory.Services;
using CheckBook.Infrastructure.Persistence;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace CheckBook.Infrastructure.Masters.Services
{
    public class CompanyService : ICompanyService
    {
        private readonly ApplicationDbContext _context;
        private readonly IAuthValidationCache? _authValidationCache;
        private readonly IAccountSeedService? _accountSeedService;
        private readonly IFinancialYearSeedService? _financialYearSeedService;
        private readonly IWarehouseService? _warehouseService;

        public CompanyService(
            ApplicationDbContext context,
            IAuthValidationCache? authValidationCache = null,
            IAccountSeedService? accountSeedService = null,
            IFinancialYearSeedService? financialYearSeedService = null,
            IWarehouseService? warehouseService = null)
        {
            _context = context;
            _authValidationCache = authValidationCache;
            _accountSeedService = accountSeedService;
            _financialYearSeedService = financialYearSeedService;
            _warehouseService = warehouseService;
        }

        private AccountDto MapAccount(Account account)
        {
            return new AccountDto
            {
                Id = account.Id,
                AccountCode = account.AccountCode,
                AccountName = account.AccountName,
                AccountGroup = account.AccountGroup,
                IsSystem = account.IsSystem,
                IsActive = account.IsActive,
            };
        }

        public async Task<IEnumerable<CompanyDto>> GetCompaniesAsync(int? userCompanyId, string userRole)
        {
            var query = _context.Companies.Where(c => c.IsActive);
            
            if (userRole != Roles.SuperAdmin)
            {
                query = query.Where(c => c.Id == userCompanyId);
            }

            var companies = await query
                .Select(c => new CompanyDto
                {
                    Id = c.Id,
                    CompanyName = c.CompanyName,
                    CompanyCode = c.CompanyCode,
                    City = c.City,
                    PinCode = c.PinCode,
                    PAN = c.PAN,
                    StateCode = c.StateCode,
                    Timezone = c.Timezone,
                    RegistrationType = c.RegistrationType,
                    BusinessType = c.BusinessType,
                    OwnerName = c.OwnerName,
                    MobileNo = c.MobileNo,
                    Email = c.Email,
                    Address = c.Address,
                    GSTNo = c.GSTNo,
                    UpiId = c.UpiId,
                    IsActive = c.IsActive
                })
                .ToListAsync();

            return companies;
        }

        public async Task<CompanyDto?> GetCompanyAsync(int id)
        {
            var company = await _context.Companies
                .Include(c => c.Accounts!)
                    .ThenInclude(a => a.ChildAccounts)
                .FirstOrDefaultAsync(c => c.Id == id && c.IsActive);

            if (company == null)
                return null;

            return new CompanyDto
            {
                Id = company.Id,
                CompanyName = company.CompanyName,
                CompanyCode = company.CompanyCode,
                City = company.City,
                PinCode = company.PinCode,
                PAN = company.PAN,
                StateCode = company.StateCode,
                Timezone = company.Timezone,
                RegistrationType = company.RegistrationType,
                BusinessType = company.BusinessType,
                OwnerName = company.OwnerName,
                MobileNo = company.MobileNo,
                Email = company.Email,
                Address = company.Address,
                GSTNo = company.GSTNo,
                UpiId = company.UpiId,
                IsActive = company.IsActive,
                Accounts = company.Accounts?.Select(MapAccount).ToList() ?? new List<AccountDto>()
            };
        }

        public async Task<int> CreateCompanyAsync(CompanyCreateDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.CompanyCode))
                throw new InvalidOperationException("Company Code is required.");
                
            if (await _context.Companies.IgnoreQueryFilters().AnyAsync(c => c.CompanyCode == dto.CompanyCode && c.IsActive))
                throw new InvalidOperationException("Company Code already exists.");

            var normalizedBizType = CompanyBusinessTypes.TryNormalize(dto.BusinessType)
                ?? throw new CheckBook.Domain.Common.Exceptions.ValidationException(
                    $"Invalid BusinessType '{dto.BusinessType}'. Allowed: {string.Join(", ", CompanyBusinessTypes.Allowed)}.");

            var company = new Company
            {
                CompanyName = dto.CompanyName,
                CompanyCode = dto.CompanyCode,
                City = dto.City,
                PinCode = dto.PinCode,
                PAN = dto.PAN,
                StateCode = dto.StateCode,
                Timezone = string.IsNullOrWhiteSpace(dto.Timezone) ? "Asia/Kolkata" : dto.Timezone,
                OwnerName = dto.OwnerName,
                MobileNo = dto.MobileNo,
                Email = dto.Email,
                Address = dto.Address,
                GSTNo = dto.GSTNo,
                UpiId = string.IsNullOrWhiteSpace(dto.UpiId) ? null : dto.UpiId.Trim(),
                RegistrationType = dto.RegistrationType,
                BusinessType = normalizedBizType,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            _context.Companies.Add(company);
            await _context.SaveChangesAsync();

            await AccountService.SeedInitialGroupsForCompanyAsync(_context, company.Id, normalizedBizType);

            return company.Id;
        }

        public async Task<int> ProvisionCompanyAsync(CompanyCreateDto dto, string createdBy, CancellationToken ct = default)
        {
            var accountSeedService = _accountSeedService ?? new AccountSeedService(_context);
            var financialYearSeedService = _financialYearSeedService ?? new FinancialYearSeedService(_context);
            var warehouseService = _warehouseService ?? new WarehouseService(_context);

            await using var transaction = _context.Database.IsRelational() && _context.Database.CurrentTransaction == null
                ? await _context.Database.BeginTransactionAsync(ct)
                : null;

            try
            {
                var companyId = await CreateCompanyAsync(dto);

                await accountSeedService.SeedDefaultAccountsAsync(companyId);

                if (dto.FinancialYearStartDate.HasValue && dto.FinancialYearEndDate.HasValue)
                {
                    var start = dto.FinancialYearStartDate.Value.Date;
                    var end = dto.FinancialYearEndDate.Value.Date;
                    var fyName = !string.IsNullOrWhiteSpace(dto.FinancialYearName)
                        ? dto.FinancialYearName.Trim()
                        : $"{start.Year}-{(end.Year % 100):D2}";

                    _context.FinancialYears.Add(new FinancialYear
                    {
                        CompanyId = companyId,
                        YearName = fyName,
                        StartDate = DateTime.SpecifyKind(start, DateTimeKind.Utc),
                        EndDate = DateTime.SpecifyKind(end, DateTimeKind.Utc),
                        IsCurrent = true,
                        IsClosed = false
                    });
                    await _context.SaveChangesAsync(ct);
                }
                else
                {
                    await financialYearSeedService.SeedDefaultFinancialYearAsync(companyId);
                }

                var existingWarehouses = await warehouseService.GetAllWarehousesAsync(companyId);
                if (!existingWarehouses.Any())
                {
                    await warehouseService.CreateWarehouseAsync(
                        companyId,
                        new WarehouseCreateDto { WarehouseCode = "MAIN", WarehouseName = "Main Warehouse" },
                        string.IsNullOrWhiteSpace(createdBy) ? "System" : createdBy);
                }

                if (transaction != null)
                {
                    await transaction.CommitAsync(ct);
                }

                return companyId;
            }
            catch
            {
                if (transaction != null)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                }
                throw;
            }
        }

        public async Task<byte[]> ExportCompanyJsonBackupAsync(int companyId, CancellationToken ct = default)
        {
            var company = await _context.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId, ct);
            var financialYears = await _context.FinancialYears.AsNoTracking().Where(f => f.CompanyId == companyId).ToListAsync(ct);
            var accounts = await _context.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId).ToListAsync(ct);
            var parties = await _context.Parties.AsNoTracking().Where(p => p.CompanyId == companyId).ToListAsync(ct);
            var products = await _context.Products.AsNoTracking().Where(p => p.CompanyId == companyId).ToListAsync(ct);
            var warehouses = await _context.Warehouses.AsNoTracking().Where(w => w.CompanyId == companyId).ToListAsync(ct);
            var invoices = await _context.Invoices.AsNoTracking()
                .Include(i => i.Items)
                .Where(i => i.CompanyId == companyId)
                .ToListAsync(ct);
            var journals = await _context.Journals.AsNoTracking()
                .Include(j => j.Lines)
                .Where(j => j.CompanyId == companyId)
                .ToListAsync(ct);

            var snapshot = new
            {
                ExportedAtUtc = DateTime.UtcNow,
                CompanyId = companyId,
                Company = company,
                FinancialYears = financialYears,
                Accounts = accounts,
                Parties = parties,
                Products = products,
                Warehouses = warehouses,
                Invoices = invoices,
                Journals = journals
            };

            return JsonSerializer.SerializeToUtf8Bytes(snapshot, new JsonSerializerOptions
            {
                WriteIndented = true,
                ReferenceHandler = ReferenceHandler.IgnoreCycles
            });
        }

        public async Task<bool> UpdateCompanyAsync(int id, CompanyCreateDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.CompanyCode))
                throw new InvalidOperationException("Company Code is required.");

            if (await _context.Companies.IgnoreQueryFilters().AnyAsync(c => c.CompanyCode == dto.CompanyCode && c.Id != id && c.IsActive))
                throw new InvalidOperationException("Company Code already exists.");

            var existingCompany = await _context.Companies.FindAsync(id);

            if (existingCompany == null)
                return false;

            var normalizedBizType = string.IsNullOrWhiteSpace(dto.BusinessType)
                ? existingCompany.BusinessType
                : (CompanyBusinessTypes.TryNormalize(dto.BusinessType)
                    ?? throw new CheckBook.Domain.Common.Exceptions.ValidationException(
                        $"Invalid BusinessType '{dto.BusinessType}'. Allowed: {string.Join(", ", CompanyBusinessTypes.Allowed)}."));

            existingCompany.CompanyName = dto.CompanyName;
            existingCompany.CompanyCode = dto.CompanyCode;
            existingCompany.City = dto.City;
            existingCompany.PinCode = dto.PinCode;
            existingCompany.PAN = dto.PAN;
            existingCompany.StateCode = dto.StateCode;
            existingCompany.Timezone = string.IsNullOrWhiteSpace(dto.Timezone) ? existingCompany.Timezone : dto.Timezone;
            existingCompany.OwnerName = dto.OwnerName;
            existingCompany.MobileNo = dto.MobileNo;
            existingCompany.Email = dto.Email;
            existingCompany.Address = dto.Address;
            existingCompany.GSTNo = dto.GSTNo;
            existingCompany.UpiId = string.IsNullOrWhiteSpace(dto.UpiId) ? null : dto.UpiId.Trim();
            existingCompany.RegistrationType = dto.RegistrationType;
            existingCompany.BusinessType = normalizedBizType;
            existingCompany.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            _authValidationCache?.EvictCompany(id);

            if (CompanyBusinessTypes.IsPartnershipOrLlp(normalizedBizType))
            {
                await AccountService.EnsurePartnershipGroupsForCompanyAsync(_context, id, normalizedBizType);
            }

            return true;
        }

        public async Task<bool> DeleteCompanyAsync(int id)
        {
            var company = await _context.Companies.FindAsync(id);

            if (company == null)
                return false;

            company.IsActive = false;
            var suffix = $"_DEL_{company.Id}";
            if (suffix.Length >= 20)
            {
                var shortSuffix = $"D{company.Id}";
                company.CompanyCode = shortSuffix.Length > 20 ? shortSuffix[..20] : shortSuffix;
            }
            else
            {
                var maxPrefixLen = 20 - suffix.Length;
                var prefix = company.CompanyCode.Length > maxPrefixLen
                    ? company.CompanyCode[..maxPrefixLen]
                    : company.CompanyCode;
                company.CompanyCode = $"{prefix}{suffix}";
            }
            company.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            _authValidationCache?.EvictCompany(id);

            return true;
        }
    }
}


