using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Infrastructure.Reports.Taxation;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    public class Phase7GstIntegrationTests : PostgreSQLIntegrationTestBase
    {
        private int GenerateCompanyId() => GenerateUniqueCompanyId();

        [Fact]
        public async Task Phase7_GstPeriod_Locking_Blocks_Changes()
        {
            var companyId = GenerateCompanyId();
            var ctx = CreateExecutionContext(companyId);
            using var context = GetDbContext(ctx);
            var (fyId, partyId, productId) = await SetupCompanyAndFinancialYear(context, companyId);

            var seq = new PostgresFakeSequenceService();
            var loc = new CheckBook.Infrastructure.Persistence.Services.PeriodLockService(context);
            var aud = new CheckBook.Tests.Unit.Services.MockAuditService();
            var invoiceService = new InvoiceService(context, seq, loc, aud);
            
            var now = DateTime.UtcNow;
            var gstPeriod = await context.GstPeriods.FirstAsync(p => p.CompanyId == companyId && p.Year == now.Year && p.Month == now.Month);
            gstPeriod.IsClosed = true;
            await context.SaveChangesAsync();

            var dto = new InvoiceCreateDto
            {
                InvoiceType = "Sales",
                InvoiceDate = now,
                PartyId = partyId,
                PlaceOfSupply = "27",
                Items = new List<InvoiceItemCreateDto>
                {
                    new InvoiceItemCreateDto { ProductId = productId, Quantity = 1, Rate = 100, Amount = 100 }
                }
            };

            await Assert.ThrowsAsync<InvalidOperationException>(() => invoiceService.CreateInvoiceAsync(dto, companyId, "test"));
        }

        [Fact]
        public async Task Phase7_ItcEligibility_Eligible_Creates_Tax_Asset()
        {
            var companyId = GenerateCompanyId();
            var ctx = CreateExecutionContext(companyId);
            using var context = GetDbContext(ctx);
            var (fyId, partyId, productId) = await SetupCompanyAndFinancialYear(context, companyId);

            var seq = new PostgresFakeSequenceService();
            var loc = new CheckBook.Infrastructure.Persistence.Services.PeriodLockService(context);
            var aud = new CheckBook.Tests.Unit.Services.MockAuditService();
            var invoiceService = new InvoiceService(context, seq, loc, aud);

            var dto = new InvoiceCreateDto
            {
                InvoiceType = "Purchase",
                InvoiceDate = DateTime.UtcNow,
                PartyId = partyId,
                PlaceOfSupply = "27", // intra-state -> CGST/SGST
                Items = new List<InvoiceItemCreateDto>
                {
                    new InvoiceItemCreateDto 
                    { 
                        ProductId = productId, Quantity = 1, Rate = 100, Amount = 118, GSTPercent = 18, 
                        ItcEligibility = ItcEligibility.Eligible 
                    }
                }
            };

            var invoiceId = await invoiceService.CreateInvoiceAsync(dto, companyId, "test");

            var invoice = await context.Invoices.Include(i => i.Journal!).ThenInclude(j => j.Lines).FirstAsync(i => i.Id == invoiceId);
            Assert.NotNull(invoice.Journal);
            
            var inputCgstAccount = await context.Accounts.FirstAsync(a => a.CompanyId == companyId && a.AccountName == "Input CGST");
            var inputSgstAccount = await context.Accounts.FirstAsync(a => a.CompanyId == companyId && a.AccountName == "Input SGST");
            
            Assert.Contains(invoice.Journal.Lines!, l => l.AccountId == inputCgstAccount.Id && l.Debit > 0);
            Assert.Contains(invoice.Journal.Lines!, l => l.AccountId == inputSgstAccount.Id && l.Debit > 0);
        }

        [Fact]
        public async Task Phase7_ItcEligibility_Ineligible_Capitalizes_To_Inventory()
        {
            var companyId = GenerateCompanyId();
            var ctx = CreateExecutionContext(companyId);
            using var context = GetDbContext(ctx);
            var (fyId, partyId, productId) = await SetupCompanyAndFinancialYear(context, companyId);

            var seq = new PostgresFakeSequenceService();
            var loc = new CheckBook.Infrastructure.Persistence.Services.PeriodLockService(context);
            var aud = new CheckBook.Tests.Unit.Services.MockAuditService();
            var invoiceService = new InvoiceService(context, seq, loc, aud);

            var dto = new InvoiceCreateDto
            {
                InvoiceType = "Purchase",
                InvoiceDate = DateTime.UtcNow,
                PartyId = partyId,
                PlaceOfSupply = "27", // intra-state
                Items = new List<InvoiceItemCreateDto>
                {
                    new InvoiceItemCreateDto 
                    { 
                        ProductId = productId, Quantity = 1, Rate = 100, Amount = 118, GSTPercent = 18, 
                        ItcEligibility = ItcEligibility.Ineligible 
                    }
                }
            };

            var invoiceId = await invoiceService.CreateInvoiceAsync(dto, companyId, "test");

            var invoice = await context.Invoices.Include(i => i.Journal!).ThenInclude(j => j.Lines).FirstAsync(i => i.Id == invoiceId);
            Assert.NotNull(invoice.Journal);
            
            var inputCgstAccount = await context.Accounts.FirstAsync(a => a.CompanyId == companyId && a.AccountName == "Input CGST");
            var inputSgstAccount = await context.Accounts.FirstAsync(a => a.CompanyId == companyId && a.AccountName == "Input SGST");
            var inventoryAccount = await context.Accounts.FirstAsync(a => a.CompanyId == companyId && a.AccountName == "Inventory");
            
            // Should NOT have Input CGST/SGST lines
            Assert.DoesNotContain(invoice.Journal.Lines!, l => l.AccountId == inputCgstAccount.Id);
            Assert.DoesNotContain(invoice.Journal.Lines!, l => l.AccountId == inputSgstAccount.Id);
            
            // Inventory should be debited by 118
            var inventoryLine = invoice.Journal.Lines!.Single(l => l.AccountId == inventoryAccount.Id);
            Assert.Equal(118m, inventoryLine.Debit);
        }

        [Fact]
        public async Task Phase7_Reports_Gstr3b_Ignores_Ineligible_ITC_From_Eligible_Total()
        {
            var companyId = GenerateCompanyId();
            var ctx = CreateExecutionContext(companyId);
            using var context = GetDbContext(ctx);
            var (fyId, partyId, productId) = await SetupCompanyAndFinancialYear(context, companyId);

            var seq = new PostgresFakeSequenceService();
            var loc = new CheckBook.Infrastructure.Persistence.Services.PeriodLockService(context);
            var aud = new CheckBook.Tests.Unit.Services.MockAuditService();
            var invoiceService = new InvoiceService(context, seq, loc, aud);
            
            // Eligible
            await invoiceService.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "Purchase", InvoiceDate = DateTime.UtcNow, PartyId = partyId, PlaceOfSupply = "27",
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = productId, Quantity = 1, Rate = 100, Amount = 118, GSTPercent = 18, ItcEligibility = ItcEligibility.Eligible } }
            }, companyId, "test");

            // Ineligible
            await invoiceService.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "Purchase", InvoiceDate = DateTime.UtcNow, PartyId = partyId, PlaceOfSupply = "27",
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = productId, Quantity = 1, Rate = 100, Amount = 118, GSTPercent = 18, ItcEligibility = ItcEligibility.Ineligible } }
            }, companyId, "test");

            var reportService = new GstReportService(context);
            var now = DateTime.UtcNow;
            var gstr3b = await reportService.GetGstr3bSummaryAsync(companyId, now.Year, now.Month);

            Assert.Equal(9m, gstr3b.EligibleItcCGST);
            Assert.Equal(9m, gstr3b.IneligibleItcCGST);
        }

        private async Task<(int fyId, int partyId, int productId)> SetupCompanyAndFinancialYear(Infrastructure.Persistence.ApplicationDbContext context, int companyId)
        {
            await context.Database.ExecuteSqlRawAsync("SET CONSTRAINTS ALL DEFERRED;");

            var company = new Domain.Masters.Company { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(), Id = companyId, CompanyName = "Test Co", StateCode = "27", RegistrationType = RegistrationType.Regular };
            context.Companies.Add(company);
            await context.SaveChangesAsync();

            var fyService = new FinancialYearAdminService(context);
            var dto = new Domain.Accounting.FinancialYear { CompanyId = companyId, YearName = "2026-27", StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc), EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc), IsCurrent = true };
            await fyService.CreateFinancialYearAsync(dto);

            // Add standard accounts and product
            var accInventory = new Domain.Accounting.Account { CompanyId = companyId, AccountName = "Inventory", AccountGroup = "Asset", AccountCode = "AST003" };
            var accSales = new Domain.Accounting.Account { CompanyId = companyId, AccountName = "Sales", AccountGroup = "Revenue", AccountCode = "INC001" };
            var accPurchase = new Domain.Accounting.Account { CompanyId = companyId, AccountName = "Purchase", AccountGroup = "Expense", AccountCode = "EXP001" };
            var accParty = new Domain.Accounting.Account { CompanyId = companyId, AccountName = "Party", AccountGroup = "Asset" };
            var accCgstOut = new Domain.Accounting.Account { CompanyId = companyId, AccountName = "Output CGST", AccountGroup = "Liability", AccountCode = "LIA005" };
            var accCgstIn = new Domain.Accounting.Account { CompanyId = companyId, AccountName = "Input CGST", AccountGroup = "Asset", AccountCode = "AST007" };
            var accSgstIn = new Domain.Accounting.Account { CompanyId = companyId, AccountName = "Input SGST", AccountGroup = "Asset", AccountCode = "AST008" };
            var accIgstIn = new Domain.Accounting.Account { CompanyId = companyId, AccountName = "Input IGST", AccountGroup = "Asset", AccountCode = "AST009" }; var accCogs = new Domain.Accounting.Account { CompanyId = companyId, AccountName = "COGS", AccountGroup = "Expense", AccountCode = "EXP006" }; var accPurchaseRet = new Domain.Accounting.Account { CompanyId = companyId, AccountName = "Purchase Return", AccountGroup = "Expense", AccountCode = "EXP002" }; var accSalesRet = new Domain.Accounting.Account { CompanyId = companyId, AccountName = "Sales Return", AccountGroup = "Revenue", AccountCode = "INC002" }; var accRound = new Domain.Accounting.Account { CompanyId = companyId, AccountName = "Round Off", AccountGroup = "Revenue", AccountCode = "INC003" };
            
            context.Accounts.AddRange(accInventory, accSales, accPurchase, accParty, accCgstOut, accCgstIn, accSgstIn, accIgstIn, accCogs, accPurchaseRet, accSalesRet, accRound);
            await context.SaveChangesAsync();

            var party = new Domain.Sales.Party { CompanyId = companyId, PartyName = "Test Party", AccountId = accParty.Id, StateCode = "27" };
            context.Parties.Add(party); var warehouse = new Domain.Inventory.Warehouse { CompanyId = companyId, WarehouseName = "Main Warehouse", WarehouseCode = "MAIN" }; context.Warehouses.Add(warehouse);
            
            var product = new Domain.Inventory.Product { CompanyId = companyId, ProductName = "Test Product", IsStockItem = true };
            context.Products.Add(product);
            
            await context.SaveChangesAsync();
            return (dto.Id, party.Id, product.Id);
        }
    }
}
