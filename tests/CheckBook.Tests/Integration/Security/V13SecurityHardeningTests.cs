using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.API;
using CheckBook.API.Configuration;
using CheckBook.API.Controllers.Administration;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Administration.DTOs;
using CheckBook.Application.AI;
using CheckBook.Application.AI.DTOs;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.GST.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Security.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.AI;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Security;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.AI;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.GST;
using CheckBook.Infrastructure.Inventory.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Infrastructure.Security.Services;
using CheckBook.Tests.Integration.API;
using CheckBook.Tests.Safety;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace CheckBook.Tests.Integration.Security
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class V13SecurityHardeningTests : PostgreSQLIntegrationTestBase
    {
        private static readonly string TestJwtKey = "V13TestOnlySuperSecretJwtSigningKey_AtLeast32Chars!";
        private static readonly string TestDpKey = "V13TestOnlyDataProtectionKey_AtLeast32Chars!";

        private sealed class StaticCurrentUserService(int companyId, string username, string role) : ICurrentUserService
        {
            public int CompanyId { get; } = companyId;
            public string Username { get; } = username;
            public string Role { get; } = role;
        }

        private sealed class DummySequenceService : ISequenceService
        {
            private int _seq;
            public Task<string> GetNextDocumentNumberAsync(int companyId, int financialYearId, string documentType, string financialYearShort)
                => Task.FromResult($"{documentType.ToUpperInvariant()}-{Interlocked.Increment(ref _seq):D4}");
        }

        private WebApplicationFactory<Program> CreateRealJwtPostgresFactory(string? environmentName = null, bool enableRateLimiting = false)
        {
            var guardedConn = TestDatabaseGuard.AssertIsolatedTestDatabase(_connectionString);
            return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                if (!string.IsNullOrWhiteSpace(environmentName))
                {
                    builder.UseEnvironment(environmentName);
                }

                builder.UseSetting("Jwt:Key", TestJwtKey);
                builder.UseSetting("DATA_PROTECTION_KEY", TestDpKey);
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:DefaultConnection"] = guardedConn,
                        ["DATABASE_URL"] = string.Empty,
                        ["Jwt:Key"] = TestJwtKey,
                        ["Jwt:Issuer"] = "CheckBookAPI",
                        ["Jwt:Audience"] = "CheckBookApp",
                        ["Jwt:AccessTokenExpiryHours"] = "12",
                        ["DATA_PROTECTION_KEY"] = TestDpKey,
                        ["BOOTSTRAP_ADMIN_ENABLED"] = "false",
                        ["RUN_MIGRATIONS_ON_STARTUP"] = "false",
                        ["Backup:AutoScheduleEnabled"] = "false",
                        ["RateLimiting:Enabled"] = enableRateLimiting ? "true" : "false"
                    });
                });

                builder.ConfigureServices(services =>
                {
                    IsolatedTestApiFactoryExtensions.RemoveDbContextRegistrations(services);
                    services.AddDbContext<ApplicationDbContext>(options =>
                        options.UseNpgsql(guardedConn));
                });
            });
        }

        private async Task<(int CompanyId, int FyId, string Username, int UserId)> SeedCompanyAndUserAsync(
            string role,
            string password,
            int? explicitUserCompanyId = null)
        {
            var companyId = GenerateUniqueCompanyId();
            var username = $"u_{role.ToLowerInvariant()}_{Guid.NewGuid():N}"[..20];

            var exec = CreateExecutionContext(companyId, role: Roles.SuperAdmin);
            await using var db = GetDbContext(exec);

            db.Companies.Add(new Company
            {
                Id = companyId,
                CompanyCode = $"V13{companyId % 100000}",
                CompanyName = $"V13 Test Co {companyId}",
                StateCode = "24",
                IsActive = true
            });

            var fy = new FinancialYear
            {
                CompanyId = companyId,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            };
            db.FinancialYears.Add(fy);

            var user = new User
            {
                CompanyId = explicitUserCompanyId ?? (role == Roles.SuperAdmin ? null : companyId),
                FullName = $"Test {role}",
                UserName = username,
                Role = role,
                IsActive = true,
                TokenVersion = 1,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(password)
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();

            return (companyId, fy.Id, username, user.Id);
        }

        private static async Task<LoginResponseDto> LoginAsync(HttpClient client, string username, string password)
        {
            var res = await client.PostAsJsonAsync("/api/User/login", new LoginDto
            {
                UserName = username,
                Password = password
            });
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            return (await res.Content.ReadFromJsonAsync<LoginResponseDto>())!;
        }

        // ====================================================================
        // F-01 & E-03: Backup RBAC + Strictly Single-Tenant Company Backup
        // ====================================================================

        [Fact]
        public async Task F01_BackupController_BlocksTenantAdminWith403_AllowsSuperAdmin_AndCompanyBackupIsTenantScoped()
        {
            var adminSeed = await SeedCompanyAndUserAsync(Roles.Admin, "AdminPass@1234");
            var otherSeed = await SeedCompanyAndUserAsync(Roles.Admin, "OtherPass@1234");
            var superSeed = await SeedCompanyAndUserAsync(Roles.SuperAdmin, "SuperPass@1234");

            // Seed unique party in each company to verify zero cross-tenant leakage in Company/backup
            await using (var dbA = GetDbContext(CreateExecutionContext(adminSeed.CompanyId, role: Roles.SuperAdmin)))
            {
                var accA = new Account { CompanyId = adminSeed.CompanyId, AccountCode = "CUST-A", AccountName = "Party Acc A", AccountGroup = "Sundry Debtors", IsActive = true };
                dbA.Accounts.Add(accA);
                await dbA.SaveChangesAsync();
                dbA.Parties.Add(new Party { CompanyId = adminSeed.CompanyId, PartyName = $"ONLY_COMPANY_A_{adminSeed.CompanyId}", AccountId = accA.Id, StateCode = "24", IsActive = true });
                await dbA.SaveChangesAsync();
            }

            await using (var dbB = GetDbContext(CreateExecutionContext(otherSeed.CompanyId, role: Roles.SuperAdmin)))
            {
                var accB = new Account { CompanyId = otherSeed.CompanyId, AccountCode = "CUST-B", AccountName = "Party Acc B", AccountGroup = "Sundry Debtors", IsActive = true };
                dbB.Accounts.Add(accB);
                await dbB.SaveChangesAsync();
                dbB.Parties.Add(new Party { CompanyId = otherSeed.CompanyId, PartyName = $"SECRET_COMPANY_B_{otherSeed.CompanyId}", AccountId = accB.Id, StateCode = "24", IsActive = true });
                await dbB.SaveChangesAsync();
            }

            using var factory = CreateRealJwtPostgresFactory();
            var adminClient = factory.CreateClient();
            var adminLogin = await LoginAsync(adminClient, adminSeed.Username, "AdminPass@1234");
            adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminLogin.Token);

            // Tenant Admin MUST get 403 Forbidden on ALL BackupController endpoints
            Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.GetAsync("/api/Backup/list")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.PostAsync("/api/Backup/create", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.PostAsync("/api/Backup/create-and-download", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.GetAsync("/api/Backup/download/test.zip")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.GetAsync("/api/Backup/download?path=test.zip")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.GetAsync("/api/Backup/download-zip?path=test.zip")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.PostAsJsonAsync("/api/Backup/verify", new BackupVerifyRequestDto { FileName = "test.zip" })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.GetAsync("/api/Backup/verify?path=test.zip")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.PostAsJsonAsync("/api/Backup/restore", new BackupRestoreRequestDto { FileName = "test.zip", ConfirmOverwrite = true })).StatusCode);

            // Tenant Admin CAN download single-company JSON backup with ZERO cross-tenant rows
            var companyBackupRes = await adminClient.PostAsync("/api/Company/backup", null);
            Assert.Equal(HttpStatusCode.OK, companyBackupRes.StatusCode);
            Assert.Equal("application/json", companyBackupRes.Content.Headers.ContentType?.MediaType);
            var backupJson = await companyBackupRes.Content.ReadAsStringAsync();
            Assert.Contains($"ONLY_COMPANY_A_{adminSeed.CompanyId}", backupJson, StringComparison.Ordinal);
            Assert.DoesNotContain($"SECRET_COMPANY_B_{otherSeed.CompanyId}", backupJson, StringComparison.Ordinal);

            // SuperAdmin CAN access BackupController
            var superClient = factory.CreateClient();
            var superLogin = await LoginAsync(superClient, superSeed.Username, "SuperPass@1234");
            superClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", superLogin.Token);
            var listRes = await superClient.GetAsync("/api/Backup/list");
            Assert.Equal(HttpStatusCode.OK, listRes.StatusCode);
        }

        // ====================================================================
        // F-02 & E-01: Immediate JWT Revocation + SuperAdmin Escalation Block
        // ====================================================================

        [Fact]
        public async Task F02_E01_JwtRevocation_OnDeactivationRoleChangeAndPasswordReset_AndAdminCannotResetSuperAdmin()
        {
            var tenantAdmin = await SeedCompanyAndUserAsync(Roles.Admin, "AdminPass@1234");
            var superAdmin = await SeedCompanyAndUserAsync(Roles.SuperAdmin, "SuperPass@1234");

            // Create an Operator inside tenantAdmin's company
            var opUsername = $"op_{Guid.NewGuid():N}"[..18];
            int opUserId;
            await using (var db = GetDbContext(CreateExecutionContext(tenantAdmin.CompanyId, role: Roles.SuperAdmin)))
            {
                var op = new User
                {
                    CompanyId = tenantAdmin.CompanyId,
                    FullName = "Operator One",
                    UserName = opUsername,
                    Role = Roles.Operator,
                    IsActive = true,
                    TokenVersion = 1,
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("OpPass@1234")
                };
                db.Users.Add(op);
                await db.SaveChangesAsync();
                opUserId = op.Id;
            }

            using var factory = CreateRealJwtPostgresFactory();

            // 1. Verify JWT lifetime is ~12 hours (not 7 days) and contains "tv" claim
            var opClient = factory.CreateClient();
            var opLogin1 = await LoginAsync(opClient, opUsername, "OpPass@1234");
            var jwt1 = new JwtSecurityTokenHandler().ReadJwtToken(opLogin1.Token);
            Assert.Equal("1", jwt1.Claims.FirstOrDefault(c => c.Type == "tv")?.Value);
            Assert.InRange((jwt1.ValidTo - jwt1.ValidFrom).TotalHours, 11.9, 12.1);

            opClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opLogin1.Token);
            Assert.Equal(HttpStatusCode.OK, (await opClient.GetAsync("/api/User/authorized-companies")).StatusCode);

            // 2. Tenant Admin cannot reset SuperAdmin password (E-01 -> 403)
            var adminClient = factory.CreateClient();
            var adminLogin = await LoginAsync(adminClient, tenantAdmin.Username, "AdminPass@1234");
            adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminLogin.Token);

            var resetSuperRes = await adminClient.PostAsJsonAsync($"/api/User/{superAdmin.UserId}/reset-password", new AdminResetPasswordDto
            {
                NewPassword = "HijackPassword@123!"
            });
            Assert.Equal(HttpStatusCode.Forbidden, resetSuperRes.StatusCode);

            var updateSuperRes = await adminClient.PutAsJsonAsync($"/api/User/{superAdmin.UserId}", new UserUpdateDto
            {
                FullName = "Tampered",
                Role = Roles.Viewer
            });
            Assert.Equal(HttpStatusCode.Forbidden, updateSuperRes.StatusCode);

            var deleteSuperRes = await adminClient.DeleteAsync($"/api/User/{superAdmin.UserId}");
            Assert.Equal(HttpStatusCode.Forbidden, deleteSuperRes.StatusCode);

            // 3. Admin resets Operator password -> old Operator JWT immediately returns 401
            var resetOpRes = await adminClient.PostAsJsonAsync($"/api/User/{opUserId}/reset-password", new AdminResetPasswordDto
            {
                NewPassword = "OpNewPass@1234"
            });
            Assert.Equal(HttpStatusCode.NoContent, resetOpRes.StatusCode);

            var revokedAfterReset = await opClient.GetAsync("/api/User/authorized-companies");
            Assert.Equal(HttpStatusCode.Unauthorized, revokedAfterReset.StatusCode);

            // 4. Operator logs in with new password, then Admin changes role -> old JWT returns 401
            var opLogin2 = await LoginAsync(opClient, opUsername, "OpNewPass@1234");
            opClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opLogin2.Token);
            Assert.Equal(HttpStatusCode.OK, (await opClient.GetAsync("/api/User/authorized-companies")).StatusCode);

            var roleChangeRes = await adminClient.PutAsJsonAsync($"/api/User/{opUserId}", new UserUpdateDto
            {
                FullName = "Operator Promoted",
                Role = Roles.Accountant
            });
            Assert.Equal(HttpStatusCode.NoContent, roleChangeRes.StatusCode);

            var revokedAfterRole = await opClient.GetAsync("/api/User/authorized-companies");
            Assert.Equal(HttpStatusCode.Unauthorized, revokedAfterRole.StatusCode);

            // 5. Operator logs in again, then Admin deactivates Operator -> JWT immediately rejected (401), including /User/context
            var opLogin3 = await LoginAsync(opClient, opUsername, "OpNewPass@1234");
            opClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opLogin3.Token);
            Assert.Equal(HttpStatusCode.OK, (await opClient.GetAsync("/api/User/authorized-companies")).StatusCode);

            var deleteOpRes = await adminClient.DeleteAsync($"/api/User/{opUserId}");
            Assert.Equal(HttpStatusCode.NoContent, deleteOpRes.StatusCode);

            Assert.Equal(HttpStatusCode.Unauthorized, (await opClient.GetAsync("/api/User/authorized-companies")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await opClient.PostAsJsonAsync("/api/User/context", new CompanyContextRequestDto { CompanyId = tenantAdmin.CompanyId })).StatusCode);

            // Also verify AuthService.GetCompanyContextAsync & GetAuthorizedCompaniesAsync reject deactivated user directly
            await using var verifyDb = GetDbContext(CreateExecutionContext(tenantAdmin.CompanyId, role: Roles.SuperAdmin));
            var authSvc = new AuthService(verifyDb, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Key"] = TestJwtKey }).Build());
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => authSvc.GetCompanyContextAsync(opUserId, tenantAdmin.CompanyId));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => authSvc.GetAuthorizedCompaniesAsync(opUserId));
        }

        // ====================================================================
        // F-03 & E-02: Concurrent FIFO Row Locking (StockTransfer & Invoice)
        // ====================================================================

        [Fact]
        public async Task F03_ConcurrentStockTransfers_DoNotDoubleConsumeSingleFifoLayer()
        {
            var companyId = GenerateUniqueCompanyId();
            var exec = CreateExecutionContext(companyId, role: Roles.SuperAdmin);

            int fyId, wh1Id, wh2Id, prodId, transferId1, transferId2;
            await using (var db = GetDbContext(exec))
            {
                db.Companies.Add(new Company { Id = companyId, CompanyCode = $"F3{companyId % 100000}", CompanyName = "FIFO Transfer Co", StateCode = "24", IsActive = true });
                var fy = new FinancialYear
                {
                    CompanyId = companyId,
                    YearName = "2026-27",
                    StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                    IsCurrent = true
                };
                db.FinancialYears.Add(fy);

                var wh1 = new Warehouse { CompanyId = companyId, WarehouseCode = "MAIN", WarehouseName = "Main", IsActive = true };
                var wh2 = new Warehouse { CompanyId = companyId, WarehouseCode = "BRANCH", WarehouseName = "Branch", IsActive = true };
                db.Warehouses.AddRange(wh1, wh2);

                var invAcc = new Account { CompanyId = companyId, AccountCode = "AST003", AccountName = "Inventory", AccountGroup = "Current Assets", IsSystem = true, IsActive = true };
                var eqtAcc = new Account { CompanyId = companyId, AccountCode = "EQT003", AccountName = "Opening Equity", AccountGroup = "Equity", IsSystem = true, IsActive = true };
                db.Accounts.AddRange(invAcc, eqtAcc);

                var prod = new Product { CompanyId = companyId, ProductCode = "P-FIFO", ProductName = "FIFO Widget", IsStockItem = true, CurrentStock = 0, IsActive = true };
                db.Products.Add(prod);
                await db.SaveChangesAsync();

                fyId = fy.Id;
                wh1Id = wh1.Id;
                wh2Id = wh2.Id;
                prodId = prod.Id;

                var seq = new DummySequenceService();
                var adjSvc = new StockAdjustmentService(db, new PeriodLockService(db), seq);
                await adjSvc.CreateAdjustmentAsync(new StockAdjustmentCreateDto
                {
                    WarehouseId = wh1Id,
                    AdjustmentDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                    AdjustmentType = "Increase",
                    Remarks = "Initial 10",
                    Lines = [new StockAdjustmentLineCreateDto { ProductId = prodId, Quantity = 10, UnitCost = 50 }]
                }, companyId, "tester");

                var transferSvc = new StockTransferService(db, seq, new PeriodLockService(db));
                transferId1 = await transferSvc.CreateTransferAsync(companyId, fyId, new StockTransferCreateDto
                {
                    TransferDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                    Remarks = "Concurrent T1",
                    Lines = [new StockTransferLineCreateDto { ProductId = prodId, FromWarehouseId = wh1Id, ToWarehouseId = wh2Id, Quantity = 8 }]
                }, "tester");

                transferId2 = await transferSvc.CreateTransferAsync(companyId, fyId, new StockTransferCreateDto
                {
                    TransferDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                    Remarks = "Concurrent T2",
                    Lines = [new StockTransferLineCreateDto { ProductId = prodId, FromWarehouseId = wh1Id, ToWarehouseId = wh2Id, Quantity = 8 }]
                }, "tester");
            }

            async Task<Exception?> PostAsync(int tid)
            {
                try
                {
                    await using var db = GetDbContext(CreateExecutionContext(companyId, role: Roles.SuperAdmin));
                    var svc = new StockTransferService(db, new DummySequenceService(), new PeriodLockService(db));
                    await svc.PostTransferAsync(companyId, fyId, tid, "tester");
                    return null;
                }
                catch (Exception ex)
                {
                    return ex;
                }
            }

            var results = await Task.WhenAll(PostAsync(transferId1), PostAsync(transferId2));
            Assert.Equal(1, results.Count(r => r == null));
            Assert.Equal(1, results.Count(r => r != null));

            await using var verifyDb = GetDbContext(CreateExecutionContext(companyId, role: Roles.SuperAdmin));
            var sourceRemaining = await verifyDb.InventoryLayers
                .Where(l => l.CompanyId == companyId && l.WarehouseId == wh1Id && l.ProductId == prodId)
                .SumAsync(l => l.RemainingQty);
            Assert.Equal(2m, sourceRemaining);

            var destRemaining = await verifyDb.InventoryLayers
                .Where(l => l.CompanyId == companyId && l.WarehouseId == wh2Id && l.ProductId == prodId)
                .SumAsync(l => l.RemainingQty);
            Assert.Equal(8m, destRemaining);

            Assert.DoesNotContain(
                await verifyDb.InventoryLayers.Where(l => l.CompanyId == companyId).ToListAsync(),
                l => l.RemainingQty < 0);
        }

        [Fact]
        public async Task E02_ConcurrentSalesInvoices_DoNotDoubleConsumeSingleFifoLayer()
        {
            var companyId = GenerateUniqueCompanyId();
            var exec = CreateExecutionContext(companyId, role: Roles.SuperAdmin);

            int partyId, prodId, whId;
            await using (var db = GetDbContext(exec))
            {
                db.Companies.Add(new Company { Id = companyId, CompanyCode = $"E2{companyId % 100000}", CompanyName = "FIFO Sales Co", StateCode = "24", IsActive = true });
                var fy = new FinancialYear
                {
                    CompanyId = companyId,
                    YearName = "2026-27",
                    StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                    IsCurrent = true
                };
                db.FinancialYears.Add(fy);

                var wh = new Warehouse { CompanyId = companyId, WarehouseCode = "MAIN", WarehouseName = "Main", IsActive = true };
                db.Warehouses.Add(wh);

                var salesAcc = new Account { CompanyId = companyId, AccountCode = "INC001", AccountName = "Sales", AccountGroup = "Direct Incomes", IsSystem = true, IsActive = true };
                var custAcc = new Account { CompanyId = companyId, AccountCode = "CUST01", AccountName = "Customer", AccountGroup = "Sundry Debtors", IsSystem = false, IsActive = true };
                var invAcc = new Account { CompanyId = companyId, AccountCode = "AST003", AccountName = "Inventory", AccountGroup = "Current Assets", IsSystem = true, IsActive = true };
                var cogsAcc = new Account { CompanyId = companyId, AccountCode = "EXP006", AccountName = "COGS", AccountGroup = "Direct Expenses", IsSystem = true, IsActive = true };
                var roundAcc = new Account { CompanyId = companyId, AccountCode = "INC003", AccountName = "Round Off", AccountGroup = "Indirect Incomes", IsSystem = true, IsActive = true };
                var eqtAcc = new Account { CompanyId = companyId, AccountCode = "EQT003", AccountName = "Opening Equity", AccountGroup = "Equity", IsSystem = true, IsActive = true };
                db.Accounts.AddRange(salesAcc, custAcc, invAcc, cogsAcc, roundAcc, eqtAcc);
                await db.SaveChangesAsync();

                var party = new Party { CompanyId = companyId, PartyName = "Buyer", AccountId = custAcc.Id, StateCode = "24", IsActive = true };
                var prod = new Product { CompanyId = companyId, ProductCode = "P-SALE", ProductName = "Sale Widget", IsStockItem = true, SalePrice = 100, CurrentStock = 0, IsActive = true };
                db.Parties.Add(party);
                db.Products.Add(prod);
                await db.SaveChangesAsync();

                partyId = party.Id;
                prodId = prod.Id;
                whId = wh.Id;

                var adjSvc = new StockAdjustmentService(db, new PeriodLockService(db), new DummySequenceService());
                await adjSvc.CreateAdjustmentAsync(new StockAdjustmentCreateDto
                {
                    WarehouseId = whId,
                    AdjustmentDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                    AdjustmentType = "Increase",
                    Remarks = "Initial 10",
                    Lines = [new StockAdjustmentLineCreateDto { ProductId = prodId, Quantity = 10, UnitCost = 50 }]
                }, companyId, "tester");
            }

            var seq = new DummySequenceService();
            async Task<Exception?> SellAsync(string suffix)
            {
                try
                {
                    await using var db = GetDbContext(CreateExecutionContext(companyId, role: Roles.SuperAdmin));
                    var auditMock = new Mock<IAuditService>();
                    var svc = new InvoiceService(db, seq, new PeriodLockService(db), auditMock.Object);
                    await svc.CreateInvoiceAsync(new InvoiceCreateDto
                    {
                        InvoiceNo = $"INV-{suffix}-{Guid.NewGuid():N}"[..16],
                        InvoiceType = "Sales",
                        InvoiceDate = new DateTime(2026, 5, 5, 0, 0, 0, DateTimeKind.Utc),
                        PartyId = partyId,
                        WarehouseId = whId,
                        Items =
                        [
                            new InvoiceItemCreateDto { ProductId = prodId, Quantity = 8, Rate = 100, Amount = 800 }
                        ]
                    }, companyId, "tester");
                    return null;
                }
                catch (Exception ex)
                {
                    return ex;
                }
            }

            var results = await Task.WhenAll(SellAsync("A"), SellAsync("B"));
            var errors = string.Join(" | ", results.Where(r => r != null).Select(r => r!.ToString()));
            Assert.True(results.Count(r => r == null) == 1, $"Expected 1 success, got {results.Count(r => r == null)}. Errors: {errors}");
            Assert.Equal(1, results.Count(r => r != null));

            await using var verifyDb = GetDbContext(CreateExecutionContext(companyId, role: Roles.SuperAdmin));
            var remainingLayerQty = await verifyDb.InventoryLayers
                .Where(l => l.CompanyId == companyId && l.ProductId == prodId)
                .SumAsync(l => l.RemainingQty);
            Assert.Equal(2m, remainingLayerQty);

            var product = await verifyDb.Products.FirstAsync(p => p.Id == prodId);
            Assert.Equal(2m, product.CurrentStock);
        }

        // ====================================================================
        // F-04: AI Endpoint SSRF Protection (DNS + Redirects)
        // ====================================================================

        [Theory]
        [InlineData("127.0.0.1")]
        [InlineData("10.0.0.5")]
        [InlineData("172.16.0.10")]
        [InlineData("192.168.1.50")]
        [InlineData("169.254.169.254")]
        [InlineData("100.64.0.1")]
        [InlineData("fc00::1")]
        [InlineData("::ffff:169.254.169.254")]
        [InlineData("::ffff:127.0.0.1")]
        public async Task F04_AiEndpointValidator_RejectsDnsResolvingToBlockedOrMappedIps(string resolvedIp)
        {
            await Assert.ThrowsAsync<BusinessException>(() =>
                AiEndpointValidator.ValidateAndNormalizeAsync(
                    AiProviderType.OpenAiCompatible,
                    "https://evil-rebinding.example.com/v1/chat/completions",
                    CancellationToken.None,
                    (_, _) => Task.FromResult(new[] { IPAddress.Parse(resolvedIp) })));
        }

        private sealed class RedirectReturningHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var res = new HttpResponseMessage(HttpStatusCode.Found);
                res.Headers.Location = new Uri("http://169.254.169.254/latest/meta-data/");
                return Task.FromResult(res);
            }
        }

        [Fact]
        public async Task F04_HybridAiModelProvider_DisablesAutoRedirect_AndRejects3xxRedirects()
        {
            using var safeHandler = AiEndpointValidator.CreateSafeSocketsHttpHandler();
            Assert.False(safeHandler.AllowAutoRedirect);

            var dbName = $"SsrfRedirect_{Guid.NewGuid():N}";
            var dpProvider = DataProtectionProvider.Create("CheckBook.Tests.SsrfRedirect");
            var protector = dpProvider.CreateProtector(CompanyAiSettingsService.DataProtectionPurpose);

            var services = new ServiceCollection();
            services.AddDbContext<ApplicationDbContext>(opts =>
                opts.UseInMemoryDatabase(dbName)
                    .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
            services.AddScoped<IExecutionContext>(_ =>
            {
                var exec = new ExecutionContextImpl();
                exec.Initialize(99, 1, ActorType.User, "admin", Roles.Admin, true);
                return exec;
            });

            using var sp = services.BuildServiceProvider();
            await using (var scope = sp.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                db.CompanyAiSettings.Add(new CompanyAiSetting
                {
                    CompanyId = 99,
                    PrimaryProvider = AiProviderType.OpenAiCompatible,
                    AllowExternalProvider = true,
                    EncryptedApiKey = protector.Protect("key-test-redirect"),
                    ModelName = "grok-3-mini",
                    CustomEndpointUrl = "https://api.x.ai/v1/chat/completions",
                    UpdatedBy = "admin",
                    UpdatedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
            }

            var httpFactory = new Mock<IHttpClientFactory>();
            httpFactory.Setup(x => x.CreateClient("AiProvider")).Returns(() => new HttpClient(new RedirectReturningHandler()));

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Ai:AllowExternalProvider"] = "true" })
                .Build();

            var execCtx = new ExecutionContextImpl();
            execCtx.Initialize(99, 1, ActorType.User, "admin", Roles.Admin, true);

            var provider = new HybridAiModelProvider(
                httpFactory.Object,
                config,
                NullLogger<HybridAiModelProvider>.Instance,
                dpProvider,
                execCtx,
                sp.GetRequiredService<IServiceScopeFactory>());

            var result = await provider.GenerateJsonAsync("sys", "user");
            Assert.Null(result);
        }

        // ====================================================================
        // F-05, F-06, F-07, F-09, E-04: Integrity, Drift, Username, DataProtection
        // ====================================================================

        [Fact]
        public async Task F05_StockTransferService_RejectsFinancialYearMismatch_OutOfRangeDate_AndClosedFy()
        {
            var companyId = GenerateUniqueCompanyId();
            var exec = CreateExecutionContext(companyId, role: Roles.SuperAdmin);
            await using var db = GetDbContext(exec);

            db.Companies.Add(new Company { Id = companyId, CompanyCode = $"F5{companyId % 100000}", CompanyName = "FY Check Co", StateCode = "24", IsActive = true });
            var fyOpen = new FinancialYear
            {
                CompanyId = companyId,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            };
            var fyOther = new FinancialYear
            {
                CompanyId = companyId,
                YearName = "2027-28",
                StartDate = new DateTime(2027, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2028, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = false,
                IsClosed = false
            };
            var fyClosed = new FinancialYear
            {
                CompanyId = companyId,
                YearName = "2025-26",
                StartDate = new DateTime(2025, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2026, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = false,
                IsClosed = true
            };
            db.FinancialYears.AddRange(fyOpen, fyOther, fyClosed);

            var wh1 = new Warehouse { CompanyId = companyId, WarehouseCode = "W1", WarehouseName = "W1", IsActive = true };
            var wh2 = new Warehouse { CompanyId = companyId, WarehouseCode = "W2", WarehouseName = "W2", IsActive = true };
            db.Warehouses.AddRange(wh1, wh2);
            var prod = new Product { CompanyId = companyId, ProductCode = "P1", ProductName = "Prod 1", IsStockItem = true, IsActive = true };
            db.Products.Add(prod);
            await db.SaveChangesAsync();

            var svc = new StockTransferService(db, new DummySequenceService(), new PeriodLockService(db));

            // Out-of-range TransferDate rejected
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CreateTransferAsync(companyId, fyOpen.Id, new StockTransferCreateDto
            {
                TransferDate = new DateTime(2027, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                Lines = [new StockTransferLineCreateDto { ProductId = prod.Id, FromWarehouseId = wh1.Id, ToWarehouseId = wh2.Id, Quantity = 1 }]
            }, "tester"));

            // Closed FY rejected
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CreateTransferAsync(companyId, fyClosed.Id, new StockTransferCreateDto
            {
                TransferDate = new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                Lines = [new StockTransferLineCreateDto { ProductId = prod.Id, FromWarehouseId = wh1.Id, ToWarehouseId = wh2.Id, Quantity = 1 }]
            }, "tester"));

            // Valid draft in fyOpen, then PostTransfer with mismatched fyOther -> rejected
            var transferId = await svc.CreateTransferAsync(companyId, fyOpen.Id, new StockTransferCreateDto
            {
                TransferDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                Lines = [new StockTransferLineCreateDto { ProductId = prod.Id, FromWarehouseId = wh1.Id, ToWarehouseId = wh2.Id, Quantity = 1 }]
            }, "tester");

            var mismatchEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                svc.PostTransferAsync(companyId, fyOther.Id, transferId, "tester"));
            Assert.Contains("mismatch", mismatchEx.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void F06_ApplicationDbContext_HasZeroPendingModelChanges()
        {
            using var db = GetDbContext(CreateExecutionContext(1, role: Roles.SuperAdmin));
            var migrationsAssembly = db.GetService<IMigrationsAssembly>();
            var modelDiffer = db.GetService<IMigrationsModelDiffer>();
            var designTimeModel = db.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>();
            var snapshotModel = migrationsAssembly.ModelSnapshot?.Model;
            var diffs = snapshotModel == null
                ? []
                : modelDiffer.GetDifferences(
                    db.GetService<Microsoft.EntityFrameworkCore.Infrastructure.IModelRuntimeInitializer>().Initialize(snapshotModel).GetRelationalModel(),
                    designTimeModel.Model.GetRelationalModel());
            var summary = string.Join("; ", diffs.Select(d => d.ToString()));
            Assert.False(db.Database.HasPendingModelChanges(), $"Pending diffs: {summary}");
        }

        [Fact]
        public async Task F07_DuplicateUsernameAcrossTenants_IsRejectedWith409Conflict()
        {
            var tenantA = await SeedCompanyAndUserAsync(Roles.Admin, "AdminA@1234");
            var tenantB = await SeedCompanyAndUserAsync(Roles.Admin, "AdminB@1234");
            var superAdmin = await SeedCompanyAndUserAsync(Roles.SuperAdmin, "SuperPass@1234");

            var sharedName = $"SharedUser_{Guid.NewGuid():N}"[..18];

            using var factory = CreateRealJwtPostgresFactory();
            var superClient = factory.CreateClient();
            var superLogin = await LoginAsync(superClient, superAdmin.Username, "SuperPass@1234");
            superClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", superLogin.Token);

            var createA = await superClient.PostAsJsonAsync("/api/User", new UserCreateDto
            {
                CompanyId = tenantA.CompanyId,
                FullName = "User In A",
                UserName = sharedName,
                Password = "Password@123",
                Role = Roles.Operator
            });
            Assert.Equal(HttpStatusCode.Created, createA.StatusCode);

            // Creating same username (different casing/whitespace) in Company B MUST fail with 409 DUPLICATE_USERNAME
            var createB = await superClient.PostAsJsonAsync("/api/User", new UserCreateDto
            {
                CompanyId = tenantB.CompanyId,
                FullName = "User In B",
                UserName = $"  {sharedName.ToUpperInvariant()}  ",
                Password = "Password@123",
                Role = Roles.Operator
            });
            Assert.Equal(HttpStatusCode.Conflict, createB.StatusCode);
            var body = await createB.Content.ReadAsStringAsync();
            Assert.Contains("DUPLICATE_USERNAME", body, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("too-short-key")]
        public void F09_DataProtectionConfiguration_ProductionRequiresAtLeast24CharKey(string? badKey)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            var execCtx = new Mock<IExecutionContext>();
            services.AddSingleton(execCtx.Object);
            services.AddDbContext<ApplicationDbContext>(opt => opt.UseInMemoryDatabase(Guid.NewGuid().ToString()));

            var dict = new Dictionary<string, string?>();
            if (badKey != null) dict["DATA_PROTECTION_KEY"] = badKey;
            var config = new ConfigurationBuilder().AddInMemoryCollection(dict).Build();

            var env = new Mock<IHostEnvironment>();
            env.Setup(e => e.EnvironmentName).Returns(Environments.Production);

            Assert.Throws<InvalidOperationException>(() =>
                DataProtectionConfiguration.Configure(services, config, env.Object));
        }

        [Fact]
        public async Task E04_CompanyController_CreateCompany_RollsBackAtomicallyOnProvisioningFailure()
        {
            var exec = CreateExecutionContext(1, role: Roles.SuperAdmin);
            await using var db = GetDbContext(exec);

            var failingWarehouseSvc = new Mock<IWarehouseService>();
            failingWarehouseSvc.Setup(w => w.GetAllWarehousesAsync(It.IsAny<int>())).ReturnsAsync(Array.Empty<WarehouseDto>());
            failingWarehouseSvc
                .Setup(w => w.CreateWarehouseAsync(It.IsAny<int>(), It.IsAny<WarehouseCreateDto>(), It.IsAny<string>()))
                .ThrowsAsync(new InvalidOperationException("Simulated warehouse provisioning failure"));

            var controller = new CompanyController(
                new CompanyService(
                    db,
                    accountSeedService: new AccountSeedService(db),
                    financialYearSeedService: new FinancialYearSeedService(db),
                    warehouseService: failingWarehouseSvc.Object),
                new StaticCurrentUserService(1, "superadmin", Roles.SuperAdmin))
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

            string uniqueCode = $"ROL{Guid.NewGuid():N}"[..9].ToUpperInvariant();
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                controller.CreateCompany(new CompanyCreateDto
                {
                    CompanyName = "Rollback Co",
                    CompanyCode = uniqueCode,
                    StateCode = "24"
                }));

            // Zero orphaned Company rows committed
            Assert.False(await db.Companies.IgnoreQueryFilters().AnyAsync(c => c.CompanyCode == uniqueCode));
        }

        // ====================================================================
        // E-05, E-06, E-07: Login 401 in Production, Forbid 403, Headers
        // ====================================================================

        [Fact]
        public async Task E05_E06_E07_ProductionLogin401_Context403_AuthorizeGuard_AndSecurityHeaders()
        {
            var userA = await SeedCompanyAndUserAsync(Roles.Admin, "AdminA@1234");
            var companyB = await SeedCompanyAndUserAsync(Roles.Admin, "AdminB@1234");

            using var factory = CreateRealJwtPostgresFactory(environmentName: Environments.Production);
            var client = factory.CreateClient();

            // E-05: Wrong password returns 401 INVALID_CREDENTIALS even in Production
            var badLogin = await client.PostAsJsonAsync("/api/User/login", new LoginDto
            {
                UserName = userA.Username,
                Password = "WrongPassword@999"
            });
            Assert.Equal(HttpStatusCode.Unauthorized, badLogin.StatusCode);
            var badJson = await badLogin.Content.ReadAsStringAsync();
            using (var doc = JsonDocument.Parse(badJson))
            {
                Assert.False(doc.RootElement.GetProperty("success").GetBoolean());
                Assert.Equal("Invalid username or password.", doc.RootElement.GetProperty("message").GetString());
                Assert.Equal("INVALID_CREDENTIALS", doc.RootElement.GetProperty("errorCode").GetString());
            }

            // E-07: Security headers are emitted on API responses
            Assert.Equal("nosniff", badLogin.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("DENY", badLogin.Headers.GetValues("X-Frame-Options").Single());
            Assert.Equal("strict-origin-when-cross-origin", badLogin.Headers.GetValues("Referrer-Policy").Single());
            Assert.Equal("camera=(), microphone=(), geolocation=()", badLogin.Headers.GetValues("Permissions-Policy").Single());

            // E-06: Unauthenticated /authorized-companies and /context return 401 ([Authorize])
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/User/authorized-companies")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/User/context", new CompanyContextRequestDto { CompanyId = companyB.CompanyId })).StatusCode);

            // E-06: Unauthorized cross-company /User/context returns clean 403 JSON (no Forbid(scheme) exception)
            var loginA = await LoginAsync(client, userA.Username, "AdminA@1234");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", loginA.Token);

            var forbiddenCtx = await client.PostAsJsonAsync("/api/User/context", new CompanyContextRequestDto { CompanyId = companyB.CompanyId });
            Assert.Equal(HttpStatusCode.Forbidden, forbiddenCtx.StatusCode);
            var forbiddenJson = await forbiddenCtx.Content.ReadAsStringAsync();
            using (var doc = JsonDocument.Parse(forbiddenJson))
            {
                Assert.False(doc.RootElement.GetProperty("success").GetBoolean());
                Assert.Equal("FORBIDDEN", doc.RootElement.GetProperty("errorCode").GetString());
            }
        }

        // ====================================================================
        // v1.3.1: H-01 Ollama SSRF, Kill-Switch & SocketsHttpHandler Checks
        // ====================================================================

        private sealed class RecordingHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
        {
            public List<Uri?> RequestedUris { get; } = new();

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                RequestedUris.Add(request.RequestUri);
                return Task.FromResult(responder(request));
            }
        }

        [Fact]
        public async Task H01_OllamaSsrf_TenantCustomUrlRejected_HandlersBlockInternal_AndExternalKillSwitchBlocksPublicOllama()
        {
            var adminSeed = await SeedCompanyAndUserAsync(Roles.Admin, "AdminPass@1234");
            using var factory = CreateRealJwtPostgresFactory();
            var client = factory.CreateClient();
            var login = await LoginAsync(client, adminSeed.Username, "AdminPass@1234");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);

            // 1. Tenant custom Ollama URL rejected when Ai:AllowTenantOllamaEndpoint is false (default)
            var rejectedOllamaRes = await client.PutAsJsonAsync("/api/ai/settings", new UpdateCompanyAiSettingsDto
            {
                PrimaryProvider = AiProviderType.Ollama,
                AllowExternalProvider = true,
                CustomEndpointUrl = "http://evil-ollama.example.com:11434",
                ModelName = "llama3.2:1b"
            });
            Assert.Equal(HttpStatusCode.BadRequest, rejectedOllamaRes.StatusCode);

            // 2. CreateSafeSocketsHttpHandler unconditionally blocks metadata/private/unspecified/non-trusted loopback
            using var safeHandler = AiEndpointValidator.CreateSafeSocketsHttpHandler();
            using var rawHttpClient = new HttpClient(safeHandler);

            foreach (var blockedUrl in new[]
            {
                "http://169.254.169.254/latest/meta-data",
                "http://127.0.0.1:5432/",
                "http://10.0.0.1:11434/api/generate",
                "http://[::1]:11434/api/generate",
                "http://[fd00:ec2::254]/latest/meta-data"
            })
            {
                var httpEx = await Assert.ThrowsAsync<HttpRequestException>(() => rawHttpClient.GetAsync(blockedUrl));
                Assert.IsType<BusinessException>(httpEx.InnerException);
            }

            // 3. HybridAiModelProvider must NOT dispatch non-loopback Ollama when Ai:AllowExternalProvider == false
            var recorder = new RecordingHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
            var httpFactoryMock = new Mock<IHttpClientFactory>();
            httpFactoryMock.Setup(x => x.CreateClient("AiProvider")).Returns(() => new HttpClient(recorder));

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Ai:PrimaryProvider"] = "Ollama",
                    ["Ai:AllowExternalProvider"] = "false",
                    ["Ai:AllowTenantOllamaEndpoint"] = "false",
                    ["Ai:OllamaBaseUrl"] = "http://public-ollama.example.com:11434",
                    ["Ai:OllamaModel"] = "llama3.2:1b"
                })
                .Build();

            var provider = new HybridAiModelProvider(httpFactoryMock.Object, config, NullLogger<HybridAiModelProvider>.Instance);
            var result = await provider.GenerateJsonAsync("sys", "prompt");
            Assert.Null(result);
            Assert.Empty(recorder.RequestedUris);
        }

        // ====================================================================
        // v1.3.1: H-03 Peer-Admin 403, Role Allowlist & 8-Char Password Floor
        // ====================================================================

        [Fact]
        public async Task H03_PeerAdminProtected403_RoleAllowlist_DefaultViewer_And8CharPassword()
        {
            Assert.Equal(Roles.Viewer, new UserCreateDto().Role);

            var adminA = await SeedCompanyAndUserAsync(Roles.Admin, "AdminPass@1234");
            var peerAdminUsername = $"peer_adm_{Guid.NewGuid():N}"[..18];
            int peerAdminId;
            await using (var db = GetDbContext(CreateExecutionContext(adminA.CompanyId, role: Roles.SuperAdmin)))
            {
                var peer = new User
                {
                    CompanyId = adminA.CompanyId,
                    FullName = "Peer Admin",
                    UserName = peerAdminUsername,
                    Role = Roles.Admin,
                    IsActive = true,
                    TokenVersion = 1,
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("PeerPass@1234")
                };
                db.Users.Add(peer);
                await db.SaveChangesAsync();
                peerAdminId = peer.Id;
            }

            using var factory = CreateRealJwtPostgresFactory();
            var client = factory.CreateClient();
            var login = await LoginAsync(client, adminA.Username, "AdminPass@1234");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);

            // Peer Admin update / delete / reset-password MUST fail with 403 Forbidden
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync($"/api/User/{peerAdminId}", new UserUpdateDto { FullName = "Hijacked", Role = Roles.Viewer })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync($"/api/User/{peerAdminId}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"/api/User/{peerAdminId}/reset-password", new AdminResetPasswordDto { NewPassword = "NewPass@1234" })).StatusCode);

            // Invalid role "User" rejected with 400 BadRequest
            var badRoleRes = await client.PostAsJsonAsync("/api/User", new UserCreateDto
            {
                CompanyId = adminA.CompanyId,
                FullName = "Bad Role User",
                UserName = $"badrole_{Guid.NewGuid():N}"[..18],
                Password = "ValidPass@1234",
                Role = "User"
            });
            Assert.Equal(HttpStatusCode.BadRequest, badRoleRes.StatusCode);

            // Short 6-char password rejected with 400 BadRequest
            var shortPassRes = await client.PostAsJsonAsync("/api/User", new UserCreateDto
            {
                CompanyId = adminA.CompanyId,
                FullName = "Short Pass User",
                UserName = $"shortp_{Guid.NewGuid():N}"[..18],
                Password = "abc123",
                Role = Roles.Viewer
            });
            Assert.Equal(HttpStatusCode.BadRequest, shortPassRes.StatusCode);
        }

        // ====================================================================
        // v1.3.1: H-04 Concurrency — CancelInvoice, UpdateInvoice & POS Shift
        // ====================================================================

        [Fact]
        public async Task H04_ConcurrentCancelInvoice_UpdateInvoiceUnionLock_And_ConcurrentPosCheckoutShiftTotals()
        {
            var companyId = GenerateUniqueCompanyId();
            var exec = CreateExecutionContext(companyId, role: Roles.SuperAdmin);
            int customerId, prodAId, prodBId, whId, fyId;

            await using (var db = GetDbContext(exec))
            {
                db.Companies.Add(new Company { Id = companyId, CompanyCode = $"H4{companyId % 100000}", CompanyName = "H04 Concurrency Co", StateCode = "24", IsActive = true });
                var fy = new FinancialYear
                {
                    CompanyId = companyId,
                    YearName = "2026-27",
                    StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                    IsCurrent = true
                };
                db.FinancialYears.Add(fy);
                var wh = new Warehouse { CompanyId = companyId, WarehouseCode = "MAIN", WarehouseName = "Main", IsActive = true };
                db.Warehouses.Add(wh);

                var cashAcc = new Account { CompanyId = companyId, AccountCode = "AST001", AccountName = "Cash", AccountGroup = "Cash-in-hand", Nature = AccountNature.Debit, IsSystem = true, IsActive = true };
                var salesAcc = new Account { CompanyId = companyId, AccountCode = "INC001", AccountName = "Sales", AccountGroup = "Direct Incomes", IsSystem = true, IsActive = true };
                var custAcc = new Account { CompanyId = companyId, AccountCode = "CUST01", AccountName = "Buyer", AccountGroup = "Sundry Debtors", IsActive = true };
                var invAcc = new Account { CompanyId = companyId, AccountCode = "AST003", AccountName = "Inventory", AccountGroup = "Current Assets", IsSystem = true, IsActive = true };
                var cogsAcc = new Account { CompanyId = companyId, AccountCode = "EXP006", AccountName = "COGS", AccountGroup = "Direct Expenses", IsSystem = true, IsActive = true };
                var roundAcc = new Account { CompanyId = companyId, AccountCode = "INC003", AccountName = "Round Off", AccountGroup = "Indirect Incomes", IsSystem = true, IsActive = true };
                var eqtAcc = new Account { CompanyId = companyId, AccountCode = "EQT003", AccountName = "Opening Equity", AccountGroup = "Equity", IsSystem = true, IsActive = true };
                db.Accounts.AddRange(cashAcc, salesAcc, custAcc, invAcc, cogsAcc, roundAcc, eqtAcc);
                await db.SaveChangesAsync();

                var party = new Party { CompanyId = companyId, PartyName = "Buyer", AccountId = custAcc.Id, StateCode = "24", IsActive = true };
                var prodA = new Product { CompanyId = companyId, ProductCode = "PA", ProductName = "Prod A", IsStockItem = true, SalePrice = 100, PurchasePrice = 50, CurrentStock = 0, IsActive = true };
                var prodB = new Product { CompanyId = companyId, ProductCode = "PB", ProductName = "Prod B", IsStockItem = true, SalePrice = 100, PurchasePrice = 50, CurrentStock = 0, IsActive = true };
                db.Parties.Add(party);
                db.Products.AddRange(prodA, prodB);
                await db.SaveChangesAsync();

                customerId = party.Id;
                prodAId = prodA.Id;
                prodBId = prodB.Id;
                whId = wh.Id;
                fyId = fy.Id;

                var adjSvc = new StockAdjustmentService(db, new PeriodLockService(db), new DummySequenceService());
                await adjSvc.CreateAdjustmentAsync(new StockAdjustmentCreateDto
                {
                    WarehouseId = whId,
                    AdjustmentDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                    AdjustmentType = "Increase",
                    Remarks = "Seed Stock",
                    Lines =
                    [
                        new StockAdjustmentLineCreateDto { ProductId = prodAId, Quantity = 20, UnitCost = 50 },
                        new StockAdjustmentLineCreateDto { ProductId = prodBId, Quantity = 20, UnitCost = 50 }
                    ]
                }, companyId, "tester");
            }

            // 1. UpdateInvoice replacing ProdA with ProdB locks union of old & new items cleanly
            var seq = new DummySequenceService();
            int editableInvoiceId;
            await using (var db = GetDbContext(CreateExecutionContext(companyId, role: Roles.SuperAdmin)))
            {
                var invSvc = new InvoiceService(db, seq, new PeriodLockService(db), new Mock<IAuditService>().Object);
                editableInvoiceId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
                {
                    InvoiceType = "Sales",
                    InvoiceDate = new DateTime(2026, 5, 5, 0, 0, 0, DateTimeKind.Utc),
                    PartyId = customerId,
                    WarehouseId = whId,
                    Items = [new InvoiceItemCreateDto { ProductId = prodAId, Quantity = 4, Rate = 100, Amount = 400 }]
                }, companyId, "tester");

                await invSvc.UpdateInvoiceAsync(editableInvoiceId, new InvoiceCreateDto
                {
                    InvoiceType = "Sales",
                    InvoiceDate = new DateTime(2026, 5, 5, 0, 0, 0, DateTimeKind.Utc),
                    PartyId = customerId,
                    WarehouseId = whId,
                    Items = [new InvoiceItemCreateDto { ProductId = prodBId, Quantity = 3, Rate = 100, Amount = 300 }]
                }, companyId, "tester");
            }

            await using (var checkDb = GetDbContext(CreateExecutionContext(companyId, role: Roles.SuperAdmin)))
            {
                Assert.Equal(20m, (await checkDb.Products.FirstAsync(p => p.Id == prodAId)).CurrentStock);
                Assert.Equal(17m, (await checkDb.Products.FirstAsync(p => p.Id == prodBId)).CurrentStock);
            }

            // 2. Concurrent CancelInvoiceAsync on the same invoice -> only 1 succeeds, stock never double-restored
            async Task<Exception?> TryCancelAsync()
            {
                try
                {
                    await using var db = GetDbContext(CreateExecutionContext(companyId, role: Roles.SuperAdmin));
                    var invSvc = new InvoiceService(db, seq, new PeriodLockService(db), new Mock<IAuditService>().Object);
                    await invSvc.CancelInvoiceAsync(editableInvoiceId, companyId, "tester");
                    return null;
                }
                catch (Exception ex)
                {
                    return ex;
                }
            }

            var cancelResults = await Task.WhenAll(TryCancelAsync(), TryCancelAsync());
            Assert.Equal(1, cancelResults.Count(r => r == null));
            Assert.Equal(1, cancelResults.Count(r => r != null));

            await using (var afterCancelDb = GetDbContext(CreateExecutionContext(companyId, role: Roles.SuperAdmin)))
            {
                Assert.Equal(20m, (await afterCancelDb.Products.FirstAsync(p => p.Id == prodBId)).CurrentStock);
            }

            // 3. Concurrent PosService.CheckoutAsync calls preserve exact shift totals
            await using (var shiftDb = GetDbContext(CreateExecutionContext(companyId, role: Roles.SuperAdmin)))
            {
                var invSvc = new InvoiceService(shiftDb, seq, new PeriodLockService(shiftDb), new Mock<IAuditService>().Object);
                var voucherSvc = new VoucherService(shiftDb, seq, new PeriodLockService(shiftDb));
                var posSvc = new PosService(shiftDb, invSvc, voucherSvc);
                await posSvc.OpenShiftAsync(companyId, "cashier", new OpenShiftRequestDto { OpeningCash = 1000m, Notes = "Morning" });
            }

            async Task<Exception?> PosSellAsync()
            {
                try
                {
                    await using var db = GetDbContext(CreateExecutionContext(companyId, role: Roles.SuperAdmin));
                    var invSvc = new InvoiceService(db, seq, new PeriodLockService(db), new Mock<IAuditService>().Object);
                    var voucherSvc = new VoucherService(db, seq, new PeriodLockService(db));
                    var posSvc = new PosService(db, invSvc, voucherSvc);
                    await posSvc.CheckoutAsync(companyId, "cashier", new PosCheckoutRequestDto
                    {
                        PartyId = customerId,
                        WarehouseId = whId,
                        FinancialYearId = fyId,
                        InvoiceDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                        IsTaxInclusive = false,
                        CashAmount = 100m,
                        Items = [new InvoiceItemCreateDto { ProductId = prodAId, Quantity = 1, Rate = 100, GSTPercent = 0, Amount = 100 }]
                    });
                    return null;
                }
                catch (Exception ex)
                {
                    return ex;
                }
            }

            var posResults = await Task.WhenAll(PosSellAsync(), PosSellAsync(), PosSellAsync());
            Assert.All(posResults, Assert.Null);

            await using var verifyPosDb = GetDbContext(CreateExecutionContext(companyId, role: Roles.SuperAdmin));
            var shift = await verifyPosDb.PosShifts.FirstAsync(s => s.CompanyId == companyId && s.Status == "Open");
            Assert.Equal(3, shift.TotalSalesCount);
            Assert.Equal(300m, shift.CashSalesTotal);
            Assert.Equal(1300m, shift.ExpectedCash);
        }

        // ====================================================================
        // v1.3.1: H-05 Active IRN Cancel Lock & Sandbox e-Invoice Gate/Badge
        // ====================================================================

        [Fact]
        public async Task H05_CancelInvoiceWithActiveIrnBlocked409_And_SandboxEInvoiceGateAndBadge()
        {
            var companyId = GenerateUniqueCompanyId();
            var exec = CreateExecutionContext(companyId, role: Roles.SuperAdmin);
            int salesId;

            await using (var db = GetDbContext(exec))
            {
                db.Companies.Add(new Company { Id = companyId, CompanyCode = $"H5{companyId % 100000}", CompanyName = "H05 eInvoice Co", Address = "101 MG Road", City = "Ahmedabad", GSTNo = "24AAAAA0000A1Z5", StateCode = "24", PinCode = "380001", IsActive = true });
                db.FinancialYears.Add(new FinancialYear
                {
                    CompanyId = companyId,
                    YearName = "2026-27",
                    StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                    IsCurrent = true
                });
                db.Warehouses.Add(new Warehouse { CompanyId = companyId, WarehouseCode = "MAIN", WarehouseName = "Main", IsActive = true });
                var salesAcc = new Account { CompanyId = companyId, AccountCode = "INC001", AccountName = "Sales", AccountGroup = "Direct Incomes", IsSystem = true, IsActive = true };
                var custAcc = new Account { CompanyId = companyId, AccountCode = "CUST01", AccountName = "Buyer", AccountGroup = "Sundry Debtors", IsActive = true };
                var invAcc = new Account { CompanyId = companyId, AccountCode = "AST003", AccountName = "Inventory", AccountGroup = "Current Assets", IsSystem = true, IsActive = true };
                var cogsAcc = new Account { CompanyId = companyId, AccountCode = "EXP006", AccountName = "COGS", AccountGroup = "Direct Expenses", IsSystem = true, IsActive = true };
                var outCgst = new Account { CompanyId = companyId, AccountCode = "LIA005", AccountName = "Output CGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true };
                var outSgst = new Account { CompanyId = companyId, AccountCode = "LIA006", AccountName = "Output SGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true };
                var roundAcc = new Account { CompanyId = companyId, AccountCode = "INC003", AccountName = "Round Off", AccountGroup = "Indirect Incomes", IsSystem = true, IsActive = true };
                db.Accounts.AddRange(salesAcc, custAcc, invAcc, cogsAcc, outCgst, outSgst, roundAcc);
                await db.SaveChangesAsync();

                var party = new Party { CompanyId = companyId, PartyName = "B2B Buyer", GSTIN = "24AABCM9999K1Z8", AccountId = custAcc.Id, StateCode = "24", Pincode = "380009", IsActive = true };
                var prod = new Product { CompanyId = companyId, ProductCode = "SVC", ProductName = "Service", IsStockItem = false, SalePrice = 1000, GSTPercent = 18, IsActive = true };
                db.Parties.Add(party);
                db.Products.Add(prod);
                await db.SaveChangesAsync();

                var invSvc = new InvoiceService(db, new DummySequenceService(), new PeriodLockService(db), new Mock<IAuditService>().Object);
                salesId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
                {
                    InvoiceType = "Sales",
                    InvoiceDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                    PartyId = party.Id,
                    Items = [new InvoiceItemCreateDto { ProductId = prod.Id, Quantity = 1, Rate = 1000, GSTPercent = 18, Amount = 1180 }]
                }, companyId, "tester");

                var eInvSvc = new EInvoiceService(db, new SandboxEInvoiceProvider());
                var irnRes = await eInvSvc.GenerateEInvoiceAsync(companyId, salesId, "tester");
                Assert.True(irnRes.IsSandbox);
                Assert.Contains("SANDBOX", irnRes.SandboxNotice ?? string.Empty, StringComparison.OrdinalIgnoreCase);

                var cancelEx = await Assert.ThrowsAsync<BusinessException>(() => invSvc.CancelInvoiceAsync(salesId, companyId, "tester"));
                Assert.Equal(409, cancelEx.HttpStatusCode);
                Assert.Equal("IRN_ACTIVE_LOCKED", cancelEx.ErrorCode);
            }

            // Production env blocks SandboxEInvoiceProvider unless AllowSandboxInProduction=true
            var prodConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
            var prodEnv = new Mock<IHostEnvironment>();
            prodEnv.Setup(e => e.EnvironmentName).Returns(Environments.Production);
            var blockedProvider = new SandboxEInvoiceProvider(prodConfig, prodEnv.Object);
            var gateEx = await Assert.ThrowsAsync<BusinessException>(() => blockedProvider.GenerateIrnAsync(new EInvoiceGenerationRequest { InvoiceNo = "INV-1" }));
            Assert.Equal("EINVOICE_SANDBOX_DISABLED", gateEx.ErrorCode);
        }

        // ====================================================================
        // v1.3.1: M-01 & M-02 — StockAdjustment, Zero-Qty FIFO & SalesReturn
        // ====================================================================

        [Fact]
        public async Task M01_M02_StockAdjustmentValidation_DuplicateProductNoZeroAlloc_And_BadSalesReturn()
        {
            var companyId = GenerateUniqueCompanyId();
            var exec = CreateExecutionContext(companyId, role: Roles.SuperAdmin);
            int custId, prodId, whId;

            await using (var db = GetDbContext(exec))
            {
                db.Companies.Add(new Company { Id = companyId, CompanyCode = $"M1{companyId % 100000}", CompanyName = "M01 M02 Co", StateCode = "24", IsActive = true });
                db.FinancialYears.Add(new FinancialYear
                {
                    CompanyId = companyId,
                    YearName = "2026-27",
                    StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                    IsCurrent = true
                });
                var wh = new Warehouse { CompanyId = companyId, WarehouseCode = "MAIN", WarehouseName = "Main", IsActive = true };
                db.Warehouses.Add(wh);

                var salesAcc = new Account { CompanyId = companyId, AccountCode = "INC001", AccountName = "Sales", AccountGroup = "Direct Incomes", IsSystem = true, IsActive = true };
                var custAcc = new Account { CompanyId = companyId, AccountCode = "CUST01", AccountName = "Buyer", AccountGroup = "Sundry Debtors", IsActive = true };
                var invAcc = new Account { CompanyId = companyId, AccountCode = "AST003", AccountName = "Inventory", AccountGroup = "Current Assets", IsSystem = true, IsActive = true };
                var cogsAcc = new Account { CompanyId = companyId, AccountCode = "EXP006", AccountName = "COGS", AccountGroup = "Direct Expenses", IsSystem = true, IsActive = true };
                var roundAcc = new Account { CompanyId = companyId, AccountCode = "INC003", AccountName = "Round Off", AccountGroup = "Indirect Incomes", IsSystem = true, IsActive = true };
                var eqtAcc = new Account { CompanyId = companyId, AccountCode = "EQT003", AccountName = "Opening Equity", AccountGroup = "Equity", IsSystem = true, IsActive = true };
                db.Accounts.AddRange(salesAcc, custAcc, invAcc, cogsAcc, roundAcc, eqtAcc);
                await db.SaveChangesAsync();

                var cust = new Party { CompanyId = companyId, PartyName = "Buyer", AccountId = custAcc.Id, StateCode = "24", IsActive = true };
                var prod = new Product { CompanyId = companyId, ProductCode = "P-DUP", ProductName = "Dup Prod", IsStockItem = true, SalePrice = 100, PurchasePrice = 50, CurrentStock = 0, IsActive = true };
                db.Parties.Add(cust);
                db.Products.Add(prod);
                await db.SaveChangesAsync();
                custId = cust.Id;
                prodId = prod.Id;
                whId = wh.Id;

                var adjSvc = new StockAdjustmentService(db, new PeriodLockService(db), new DummySequenceService());

                // Unknown AdjustmentType rejected
                await Assert.ThrowsAsync<ValidationException>(() => adjSvc.CreateAdjustmentAsync(new StockAdjustmentCreateDto
                {
                    WarehouseId = whId,
                    AdjustmentDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                    AdjustmentType = "WriteOff",
                    Lines = [new StockAdjustmentLineCreateDto { ProductId = prodId, Quantity = 1, UnitCost = 10 }]
                }, companyId, "tester"));

                // Negative UnitCost rejected
                await Assert.ThrowsAsync<ValidationException>(() => adjSvc.CreateAdjustmentAsync(new StockAdjustmentCreateDto
                {
                    WarehouseId = whId,
                    AdjustmentDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                    AdjustmentType = "Increase",
                    Lines = [new StockAdjustmentLineCreateDto { ProductId = prodId, Quantity = 1, UnitCost = -5m }]
                }, companyId, "tester"));

                // Two separate layers (5 @ 40, 5 @ 60)
                await adjSvc.CreateAdjustmentAsync(new StockAdjustmentCreateDto
                {
                    WarehouseId = whId,
                    AdjustmentDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                    AdjustmentType = "Increase",
                    Remarks = "Layer 1",
                    Lines = [new StockAdjustmentLineCreateDto { ProductId = prodId, Quantity = 5, UnitCost = 40 }]
                }, companyId, "tester");

                await adjSvc.CreateAdjustmentAsync(new StockAdjustmentCreateDto
                {
                    WarehouseId = whId,
                    AdjustmentDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                    AdjustmentType = "Increase",
                    Remarks = "Layer 2",
                    Lines = [new StockAdjustmentLineCreateDto { ProductId = prodId, Quantity = 5, UnitCost = 60 }]
                }, companyId, "tester");

                var invSvc = new InvoiceService(db, new DummySequenceService(), new PeriodLockService(db), new Mock<IAuditService>().Object);
                int salesId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
                {
                    InvoiceType = "Sales",
                    InvoiceDate = new DateTime(2026, 5, 5, 0, 0, 0, DateTimeKind.Utc),
                    PartyId = custId,
                    WarehouseId = whId,
                    Items =
                    [
                        new InvoiceItemCreateDto { ProductId = prodId, Quantity = 5, Rate = 100, Amount = 500 },
                        new InvoiceItemCreateDto { ProductId = prodId, Quantity = 5, Rate = 100, Amount = 500 }
                    ]
                }, companyId, "tester");

                var allocs = await db.FIFOAllocations.Where(a => a.CompanyId == companyId).ToListAsync();
                Assert.DoesNotContain(allocs, a => a.Quantity <= 0m);

                // Bad OriginalInvoiceItemId fails with ValidationException (400), never NullReferenceException (500)
                await Assert.ThrowsAsync<ValidationException>(() => invSvc.CreateInvoiceAsync(new InvoiceCreateDto
                {
                    InvoiceType = "SalesReturn",
                    OriginalInvoiceId = salesId,
                    NoteReason = "Damaged",
                    InvoiceDate = new DateTime(2026, 5, 6, 0, 0, 0, DateTimeKind.Utc),
                    PartyId = custId,
                    WarehouseId = whId,
                    Items = [new InvoiceItemCreateDto { ProductId = prodId, OriginalInvoiceItemId = 9999999, Quantity = 1, Rate = 100, Amount = 100 }]
                }, companyId, "tester"));
            }
        }
    }
}
