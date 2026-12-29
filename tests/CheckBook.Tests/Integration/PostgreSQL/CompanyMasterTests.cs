using System;
using System.Threading.Tasks;
using Xunit;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Domain.Common;
using CheckBook.Infrastructure.Masters.Services;
using Microsoft.EntityFrameworkCore;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class CompanyMasterTests : PostgreSQLIntegrationTestBase
    {
        [Fact]
        public async Task CreateCompany_Fails_If_CompanyCode_Empty()
        {
            var ctx = CreateExecutionContext(1);
            using var db = GetDbContext(ctx);
            var service = new CompanyService(db);

            var dto = new CompanyCreateDto
            {
                CompanyName = "Test Company",
                CompanyCode = ""
            };

            await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateCompanyAsync(dto));
        }

        [Fact]
        public async Task CreateCompany_Fails_If_CompanyCode_Duplicate_Across_Tenants()
        {
            var ctx1 = CreateExecutionContext(1, role: Roles.SuperAdmin);
            using var db1 = GetDbContext(ctx1);
            var service1 = new CompanyService(db1);

            var code = Guid.NewGuid().ToString().Substring(0, 8);
            var dto1 = new CompanyCreateDto { CompanyName = "First", CompanyCode = code };
            await service1.CreateCompanyAsync(dto1);

            var ctx2 = CreateExecutionContext(2, role: Roles.SuperAdmin);
            using var db2 = GetDbContext(ctx2);
            var service2 = new CompanyService(db2);
            
            var dto2 = new CompanyCreateDto { CompanyName = "Second", CompanyCode = code };
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service2.CreateCompanyAsync(dto2));
            Assert.Equal("Company Code already exists.", ex.Message);
        }

        [Fact]
        public async Task CreateCompany_Fails_If_CompanyCode_Duplicate()
        {
            var ctx = CreateExecutionContext(1, role: Roles.SuperAdmin);
            using var db = GetDbContext(ctx);
            var service = new CompanyService(db);

            var code = Guid.NewGuid().ToString().Substring(0, 8);
            var dto1 = new CompanyCreateDto
            {
                CompanyName = "First",
                CompanyCode = code
            };
            await service.CreateCompanyAsync(dto1);

            var dto2 = new CompanyCreateDto
            {
                CompanyName = "Second",
                CompanyCode = code
            };
            
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateCompanyAsync(dto2));
            Assert.Contains("exists", ex.Message);
        }

        [Fact]
        public async Task DeleteCompany_Allows_Reusing_Same_CompanyCode()
        {
            var ctx = CreateExecutionContext(1, role: Roles.SuperAdmin);
            using var db = GetDbContext(ctx);
            var service = new CompanyService(db);

            var code = $"REUSE{Guid.NewGuid():N}"[..10].ToUpperInvariant();
            var firstId = await service.CreateCompanyAsync(new CompanyCreateDto
            {
                CompanyName = "Reuse Original",
                CompanyCode = code
            });
            Assert.True(firstId > 0);

            var deleted = await service.DeleteCompanyAsync(firstId);
            Assert.True(deleted);

            var secondId = await service.CreateCompanyAsync(new CompanyCreateDto
            {
                CompanyName = "Reuse Recreated",
                CompanyCode = code
            });
            Assert.True(secondId > firstId);

            var deletedRecord = await db.Companies.IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Id == firstId);
            Assert.NotNull(deletedRecord);
            Assert.False(deletedRecord!.IsActive);
            Assert.True(deletedRecord.CompanyCode.Length <= 20);
            Assert.Contains($"_DEL_{firstId}", deletedRecord.CompanyCode);

            // Also verify 20-char max-length codes truncate cleanly on soft-delete and can be reused
            var longCode = $"MAXLEN{Guid.NewGuid():N}"[..20].ToUpperInvariant();
            var longId = await service.CreateCompanyAsync(new CompanyCreateDto
            {
                CompanyName = "Max Length First",
                CompanyCode = longCode
            });
            Assert.True(await service.DeleteCompanyAsync(longId));

            var longRecreatedId = await service.CreateCompanyAsync(new CompanyCreateDto
            {
                CompanyName = "Max Length Recreated",
                CompanyCode = longCode
            });
            Assert.True(longRecreatedId > longId);
        }
    }
}





