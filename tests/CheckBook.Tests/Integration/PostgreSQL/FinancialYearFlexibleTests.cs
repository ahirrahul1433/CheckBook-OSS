using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using CheckBook.API.Controllers.Administration;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Domain.Masters;
using CheckBook.Infrastructure.Masters.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class FinancialYearFlexibleTests : PostgreSQLIntegrationTestBase
    {
        private static FinancialYearController CreateController(FinancialYearAdminService svc, int companyId)
        {
            var controller = new FinancialYearController(svc);
            var identity = new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, "tester"),
                new Claim("companyId", companyId.ToString()),
                new Claim(ClaimTypes.Role, "Admin")
            }, "TestAuth");
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            };
            return controller;
        }

        [Fact]
        public async Task FinancialYear_Supports_CustomFirstFy_ContiguousNextFy_RejectsGaps_And_Activates()
        {
            int companyId = new Random(Guid.NewGuid().GetHashCode()).Next(500000, 999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            db.Companies.Add(new Company
            {
                Id = companyId,
                CompanyName = $"FY Flex Co {companyId}",
                CompanyCode = $"FYF{companyId}",
                StateCode = "24",
                IsActive = true
            });
            await db.SaveChangesAsync();

            var svc = new FinancialYearAdminService(db);
            var ctrl = CreateController(svc, companyId);

            // 1. Custom first FY: Jan 2026 - Dec 2026
            var res1 = await ctrl.PostFinancialYear(new FinancialYearCreateUpdateDto
            {
                YearName = "Jan 2026 - Dec 2026",
                StartDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true
            });
            var created1 = Assert.IsType<CreatedAtActionResult>(res1.Result);
            var fy1 = Assert.IsType<FinancialYearDto>(created1.Value);
            Assert.True(fy1.IsCurrent);

            var periods1 = await db.GstPeriods.Where(g => g.FinancialYearId == fy1.Id).ToListAsync();
            Assert.Equal(12, periods1.Count);

            // 2. Reject gapped FY (starts 2027-01-05 instead of 2027-01-01)
            var gappedRes = await ctrl.PostFinancialYear(new FinancialYearCreateUpdateDto
            {
                YearName = "Gapped 2027",
                StartDate = new DateTime(2027, 1, 5, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2028, 1, 4, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = false
            });
            Assert.IsType<BadRequestObjectResult>(gappedRes.Result);

            // 3. Reject overlapping FY
            var overlapRes = await ctrl.PostFinancialYear(new FinancialYearCreateUpdateDto
            {
                YearName = "Overlap 2026",
                StartDate = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 5, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = false
            });
            Assert.IsType<BadRequestObjectResult>(overlapRes.Result);

            // 4. Contiguous next FY: Jan 2027 - Dec 2027
            var res2 = await ctrl.PostFinancialYear(new FinancialYearCreateUpdateDto
            {
                YearName = "Jan 2027 - Dec 2027",
                StartDate = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = false
            });
            var created2 = Assert.IsType<CreatedAtActionResult>(res2.Result);
            var fy2 = Assert.IsType<FinancialYearDto>(created2.Value);
            Assert.False(fy2.IsCurrent);

            // 5. Activate FY 2 -> FY 1 must become IsCurrent = false
            var actRes = await ctrl.ActivateFinancialYear(fy2.Id);
            var okAct = Assert.IsType<OkObjectResult>(actRes.Result);
            var activatedDto = Assert.IsType<FinancialYearDto>(okAct.Value);
            Assert.True(activatedDto.IsCurrent);

            var all = await db.FinancialYears.AsNoTracking().Where(f => f.CompanyId == companyId).ToListAsync();
            Assert.False(all.First(f => f.Id == fy1.Id).IsCurrent);
            Assert.True(all.First(f => f.Id == fy2.Id).IsCurrent);
        }
    }
}
