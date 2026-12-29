using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using CheckBook.API.Controllers.Administration;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Domain.Common;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Inventory.Services;
using CheckBook.Infrastructure.Masters.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class CompanyProvisioningTests : PostgreSQLIntegrationTestBase
    {
        private sealed class FakeSuperAdminUserService : ICurrentUserService
        {
            public int CompanyId => 1;
            public string Username => "superadmin";
            public string Role => Roles.SuperAdmin;
        }

        [Fact]
        public async Task CreateCompany_PersistsProprietorDetailsAddressGstin_And_CustomFinancialYear()
        {
            var probeCtx = CreateExecutionContext(1, role: Roles.SuperAdmin);
            using var db = GetDbContext(probeCtx);

            var companyService = new CompanyService(
                db,
                accountSeedService: new AccountSeedService(db),
                financialYearSeedService: new FinancialYearSeedService(db),
                warehouseService: new WarehouseService(db));

            var controller = new CompanyController(
                companyService,
                new FakeSuperAdminUserService())
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(
                        [
                            new Claim(ClaimTypes.NameIdentifier, "1"),
                            new Claim(ClaimTypes.Name, "superadmin"),
                            new Claim(ClaimTypes.Role, Roles.SuperAdmin)
                        ], "TestAuth"))
                    }
                }
            };

            // 1. Invalid FY end date <= start date returns 400 BadRequest
            var invalidRes = await controller.CreateCompany(new CompanyCreateDto
            {
                CompanyName = "Invalid Dates Co",
                CompanyCode = "INV" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(),
                FinancialYearStartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                FinancialYearEndDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
            });
            Assert.IsType<BadRequestObjectResult>(invalidRes.Result);

            // 2. Valid company with Proprietor details, Address, GSTIN, and custom FY
            string uniqueCode = "CMP" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
            var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var end = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc);

            var createRes = await controller.CreateCompany(new CompanyCreateDto
            {
                CompanyName = "Saurashtra Milk Distributors",
                CompanyCode = uniqueCode,
                OwnerName = "Rameshbhai Patel",
                MobileNo = "9876543210",
                Address = "Plot 14, GIDC Phase II, Rajkot",
                City = "Rajkot",
                StateCode = "24",
                GSTNo = "24AABCS1234F1Z5",
                PAN = "AABCS1234F",
                RegistrationType = RegistrationType.Regular,
                FinancialYearName = "CY-2026",
                FinancialYearStartDate = start,
                FinancialYearEndDate = end
            });

            var created = Assert.IsType<CreatedAtActionResult>(createRes.Result);
            int companyId = Convert.ToInt32(created.RouteValues!["id"]);

            var savedCompany = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == companyId);
            Assert.Equal("Saurashtra Milk Distributors", savedCompany.CompanyName);
            Assert.Equal(uniqueCode, savedCompany.CompanyCode);
            Assert.Equal("Rameshbhai Patel", savedCompany.OwnerName);
            Assert.Equal("9876543210", savedCompany.MobileNo);
            Assert.Equal("Plot 14, GIDC Phase II, Rajkot", savedCompany.Address);
            Assert.Equal("Rajkot", savedCompany.City);
            Assert.Equal("24", savedCompany.StateCode);
            Assert.Equal("24AABCS1234F1Z5", savedCompany.GSTNo);
            Assert.Equal("AABCS1234F", savedCompany.PAN);
            Assert.Equal(RegistrationType.Regular, savedCompany.RegistrationType);

            var fys = await db.FinancialYears.IgnoreQueryFilters()
                .Where(f => f.CompanyId == companyId)
                .ToListAsync();
            var fy = Assert.Single(fys);
            Assert.Equal("CY-2026", fy.YearName);
            Assert.Equal(start.Date, fy.StartDate.Date);
            Assert.Equal(end.Date, fy.EndDate.Date);
            Assert.True(fy.IsCurrent);
            Assert.False(fy.IsClosed);

            Assert.True(await db.Accounts.IgnoreQueryFilters().AnyAsync(a => a.CompanyId == companyId));
            Assert.True(await db.Warehouses.IgnoreQueryFilters().AnyAsync(w => w.CompanyId == companyId));
        }
    }
}
