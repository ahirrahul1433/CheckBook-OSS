using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Inventory.Reports.Services;
using CheckBook.Infrastructure.Purchase.Reports.Services;
using CheckBook.Infrastructure.Sales.Reports.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class ReportUtcAndSalesReturnTests : PostgreSQLIntegrationTestBase
    {
        private sealed class ReportFixture
        {
            public int CompanyId { get; init; }
            public int FinancialYearId { get; init; }
            public int CustomerPartyId { get; init; }
            public int SupplierPartyId { get; init; }
            public int ProductId { get; init; }
        }

        private async Task<ReportFixture> SeedFixtureAsync()
        {
            int companyId = GenerateUniqueCompanyId();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            var company = new Company
            {
                Id = companyId,
                CompanyName = $"UTC Report Co {companyId}",
                CompanyCode = $"UR{companyId}",
                StateCode = "24",
                IsActive = true
            };
            db.Companies.Add(company);

            var fy = new FinancialYear
            {
                CompanyId = companyId,
                YearName = $"2026-27-{Guid.NewGuid().ToString()[..6]}",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            };
            db.FinancialYears.Add(fy);

            var custAcc = new Account
            {
                CompanyId = companyId,
                AccountCode = $"CUST-{Guid.NewGuid().ToString()[..6]}",
                AccountName = "Customer Alpha Acc",
                AccountGroup = "Sundry Debtors",
                IsActive = true
            };
            var suppAcc = new Account
            {
                CompanyId = companyId,
                AccountCode = $"SUPP-{Guid.NewGuid().ToString()[..6]}",
                AccountName = "Supplier Beta Acc",
                AccountGroup = "Sundry Creditors",
                IsActive = true
            };
            var salesAcc = new Account
            {
                CompanyId = companyId,
                AccountCode = $"SALE-{Guid.NewGuid().ToString()[..6]}",
                AccountName = "Sales Account",
                AccountGroup = "Direct Incomes",
                IsActive = true
            };
            var purchaseAcc = new Account
            {
                CompanyId = companyId,
                AccountCode = $"PUR-{Guid.NewGuid().ToString()[..6]}",
                AccountName = "Purchase Account",
                AccountGroup = "Direct Expenses",
                IsActive = true
            };
            db.Accounts.AddRange(custAcc, suppAcc, salesAcc, purchaseAcc);
            await db.SaveChangesAsync();

            var customer = new Party
            {
                CompanyId = companyId,
                AccountId = custAcc.Id,
                PartyName = "Customer Alpha",
                PartyType = "Customer",
                StateCode = "24",
                IsActive = true
            };
            var supplier = new Party
            {
                CompanyId = companyId,
                AccountId = suppAcc.Id,
                PartyName = "Supplier Beta",
                PartyType = "Supplier",
                StateCode = "24",
                IsActive = true
            };
            var product = new Product
            {
                CompanyId = companyId,
                ProductCode = $"PRD-{Guid.NewGuid().ToString()[..6]}",
                ProductName = "Groundnut Oil Tin",
                Unit = "TIN",
                IsActive = true
            };
            db.Parties.AddRange(customer, supplier);
            db.Products.Add(product);
            await db.SaveChangesAsync();

            var d1 = new DateTime(2026, 4, 10, 10, 30, 0, DateTimeKind.Utc);
            var d2 = new DateTime(2026, 4, 15, 16, 45, 0, DateTimeKind.Utc);

            // Sales Invoice (+1000 gross, +100 disc, +81 CGST +81 SGST, +1062 net, qty 10)
            var salesInv = new Invoice
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                PartyId = customer.Id,
                InvoiceType = "Sales",
                InvoiceNo = $"SI-{companyId}-1",
                InvoiceDate = d1,
                GrossAmount = 1000m,
                DiscountAmount = 100m,
                CGSTAmount = 81m,
                SGSTAmount = 81m,
                IGSTAmount = 0m,
                NetAmount = 1062m,
                Items = new List<InvoiceItem>
                {
                    new() { CompanyId = companyId, ProductId = product.Id, Quantity = 10m, Rate = 100m, Discount = 100m }
                }
            };

            // Sales Return (-200 gross, 0 disc, -18 CGST -18 SGST, -236 net, qty 2)
            var salesRet = new Invoice
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                PartyId = customer.Id,
                InvoiceType = "SalesReturn",
                InvoiceNo = $"SR-{companyId}-1",
                InvoiceDate = d2,
                GrossAmount = 200m,
                DiscountAmount = 0m,
                CGSTAmount = 18m,
                SGSTAmount = 18m,
                IGSTAmount = 0m,
                NetAmount = 236m,
                Items = new List<InvoiceItem>
                {
                    new() { CompanyId = companyId, ProductId = product.Id, Quantity = 2m, Rate = 100m, Discount = 0m }
                }
            };

            // Purchase Invoice (+500 gross, 0 disc, +45 CGST +45 SGST, +590 net, qty 5)
            var purInv = new Invoice
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                PartyId = supplier.Id,
                InvoiceType = "Purchase",
                InvoiceNo = $"PI-{companyId}-1",
                InvoiceDate = d1,
                GrossAmount = 500m,
                DiscountAmount = 0m,
                CGSTAmount = 45m,
                SGSTAmount = 45m,
                IGSTAmount = 0m,
                NetAmount = 590m,
                Items = new List<InvoiceItem>
                {
                    new() { CompanyId = companyId, ProductId = product.Id, Quantity = 5m, Rate = 100m, Discount = 0m }
                }
            };

            // Purchase Return (-100 gross, 0 disc, -9 CGST -9 SGST, -118 net, qty 1)
            var purRet = new Invoice
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                PartyId = supplier.Id,
                InvoiceType = "PurchaseReturn",
                InvoiceNo = $"PR-{companyId}-1",
                InvoiceDate = d2,
                GrossAmount = 100m,
                DiscountAmount = 0m,
                CGSTAmount = 9m,
                SGSTAmount = 9m,
                IGSTAmount = 0m,
                NetAmount = 118m,
                Items = new List<InvoiceItem>
                {
                    new() { CompanyId = companyId, ProductId = product.Id, Quantity = 1m, Rate = 100m, Discount = 0m }
                }
            };

            db.Invoices.AddRange(salesInv, salesRet, purInv, purRet);
            await db.SaveChangesAsync();

            db.Journals.AddRange(
                new Journal
                {
                    CompanyId = companyId,
                    FinancialYearId = fy.Id,
                    VoucherDate = d1,
                    VoucherType = "Sales",
                    VoucherNo = $"SI-{companyId}-1",
                    Status = JournalStatus.Posted,
                    Lines = new List<JournalLine>
                    {
                        new() { AccountId = custAcc.Id, InvoiceId = salesInv.Id, Debit = 1062m, Credit = 0m },
                        new() { AccountId = salesAcc.Id, Debit = 0m, Credit = 1062m }
                    }
                },
                new Journal
                {
                    CompanyId = companyId,
                    FinancialYearId = fy.Id,
                    VoucherDate = d2,
                    VoucherType = "CreditNote",
                    VoucherNo = $"SR-{companyId}-1",
                    Status = JournalStatus.Posted,
                    Lines = new List<JournalLine>
                    {
                        new() { AccountId = salesAcc.Id, Debit = 236m, Credit = 0m },
                        new() { AccountId = custAcc.Id, Debit = 0m, Credit = 236m }
                    }
                },
                new Journal
                {
                    CompanyId = companyId,
                    FinancialYearId = fy.Id,
                    VoucherDate = d1,
                    VoucherType = "Purchase",
                    VoucherNo = $"PI-{companyId}-1",
                    Status = JournalStatus.Posted,
                    Lines = new List<JournalLine>
                    {
                        new() { AccountId = purchaseAcc.Id, Debit = 590m, Credit = 0m },
                        new() { AccountId = suppAcc.Id, InvoiceId = purInv.Id, Debit = 0m, Credit = 590m }
                    }
                },
                new Journal
                {
                    CompanyId = companyId,
                    FinancialYearId = fy.Id,
                    VoucherDate = d2,
                    VoucherType = "DebitNote",
                    VoucherNo = $"PR-{companyId}-1",
                    Status = JournalStatus.Posted,
                    Lines = new List<JournalLine>
                    {
                        new() { AccountId = suppAcc.Id, Debit = 118m, Credit = 0m },
                        new() { AccountId = purchaseAcc.Id, Debit = 0m, Credit = 118m }
                    }
                });
            await db.SaveChangesAsync();

            return new ReportFixture
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                CustomerPartyId = customer.Id,
                SupplierPartyId = supplier.Id,
                ProductId = product.Id
            };
        }

        [Theory]
        [InlineData(DateTimeKind.Local)]
        [InlineData(DateTimeKind.Unspecified)]
        public async Task SalesReportService_IncludesSalesReturns_AndHandlesNonUtcDateKinds(DateTimeKind kind)
        {
            var f = await SeedFixtureAsync();
            var from = new DateTime(2026, 4, 1, 0, 0, 0, kind);
            var to = new DateTime(2026, 4, 15, 0, 0, 0, kind); // date-only on return date with intra-day DB timestamp

            var ctx = CreateExecutionContext(f.CompanyId);
            using var db = GetDbContext(ctx);
            var service = new SalesReportService(db);

            var customerWise = (await service.GetCustomerWiseSalesAsync(f.CompanyId, from, to)).ToList();
            var custRow = Assert.Single(customerWise);
            Assert.Equal(f.CustomerPartyId, custRow.PartyId);
            Assert.Equal(1, custRow.InvoiceCount);
            Assert.Equal(800m, custRow.TotalGrossAmount);
            Assert.Equal(100m, custRow.TotalDiscount);
            Assert.Equal(126m, custRow.TotalTaxAmount);
            Assert.Equal(826m, custRow.TotalNetAmount);

            var productWise = (await service.GetProductWiseSalesAsync(f.CompanyId, from, to)).ToList();
            var prodRow = Assert.Single(productWise);
            Assert.Equal(f.ProductId, prodRow.ProductId);
            Assert.Equal(8m, prodRow.TotalQuantity);
            Assert.Equal(700m, prodRow.TotalSalesValue);

            var monthlySummary = (await service.GetSalesSummaryAsync(f.CompanyId, from, to, "Month")).ToList();
            var monthRow = Assert.Single(monthlySummary);
            Assert.Equal(DateTimeKind.Utc, monthRow.Date.Kind);
            Assert.Equal(new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc), monthRow.Date);
            Assert.Equal(1, monthRow.InvoiceCount);
            Assert.Equal(800m, monthRow.TotalGrossAmount);
            Assert.Equal(826m, monthRow.TotalNetAmount);

            var dailySummary = (await service.GetSalesSummaryAsync(f.CompanyId, from, to, "Day")).ToList();
            Assert.Equal(2, dailySummary.Count);
            Assert.Equal(1062m, dailySummary[0].TotalNetAmount);
            Assert.Equal(-236m, dailySummary[1].TotalNetAmount);

            var taxSummary = (await service.GetTaxSummaryAsync(f.CompanyId, from, to)).ToList();
            Assert.Equal(63m, taxSummary.Single(t => t.TaxType == "CGST").TotalTaxAmount);
            Assert.Equal(63m, taxSummary.Single(t => t.TaxType == "SGST").TotalTaxAmount);
        }

        [Theory]
        [InlineData(DateTimeKind.Local)]
        [InlineData(DateTimeKind.Unspecified)]
        public async Task Purchase_TrialBalance_AndOutstanding_HandleNonUtcDateKinds(DateTimeKind kind)
        {
            var f = await SeedFixtureAsync();
            var from = new DateTime(2026, 4, 1, 0, 0, 0, kind);
            var asOfOnReturnDate = new DateTime(2026, 4, 15, 0, 0, 0, kind);

            var ctx = CreateExecutionContext(f.CompanyId);
            using var db = GetDbContext(ctx);

            // 1. PurchaseReportService
            var purchaseService = new PurchaseReportService(db);
            var suppWise = Assert.Single(await purchaseService.GetSupplierWisePurchaseAsync(f.CompanyId, from, asOfOnReturnDate));
            Assert.Equal(f.SupplierPartyId, suppWise.PartyId);
            Assert.Equal(1, suppWise.InvoiceCount);
            Assert.Equal(472m, suppWise.TotalNetAmount);

            var purMonth = Assert.Single(await purchaseService.GetPurchaseSummaryAsync(f.CompanyId, from, asOfOnReturnDate, "Month"));
            Assert.Equal(DateTimeKind.Utc, purMonth.Date.Kind);
            Assert.Equal(472m, purMonth.TotalNetAmount);

            var purTax = (await purchaseService.GetTaxSummaryAsync(f.CompanyId, from, asOfOnReturnDate)).ToList();
            Assert.Equal(36m, purTax.Single(t => t.TaxType == "CGST").TotalTaxAmount);

            // 2. TrialBalanceService
            var tbService = new TrialBalanceService(db);
            var tb = await tbService.GetTrialBalanceAsync(f.CompanyId, f.FinancialYearId, asOfOnReturnDate);
            Assert.NotEmpty(tb);
            Assert.Contains(tb, r => r.AccountName == "Customer Alpha Acc" && r.ClosingDebit == 826m);
            Assert.Contains(tb, r => r.AccountName == "Supplier Beta Acc" && r.ClosingCredit == 472m);

            // 3. OutstandingService
            var outstandingService = new OutstandingService(db);
            var custOutstanding = await outstandingService.GetCustomerOutstandingAsync(f.CompanyId, null, asOfOnReturnDate);
            Assert.Single(custOutstanding);
            Assert.Equal(1062m, custOutstanding[0].TotalAmount);

            var suppOutstanding = await outstandingService.GetSupplierOutstandingAsync(f.CompanyId, null, asOfOnReturnDate);
            Assert.Single(suppOutstanding);
            Assert.Equal(590m, suppOutstanding[0].TotalAmount);

            var ageing = await outstandingService.GetOutstandingAgeingAsync(f.CompanyId, "Customer", asOfOnReturnDate);
            Assert.Equal(DateTimeKind.Utc, ageing.AsOfDate.Kind);
            Assert.Equal(1062m, ageing.TotalOutstanding);
        }

        [Theory]
        [InlineData(DateTimeKind.Local)]
        [InlineData(DateTimeKind.Unspecified)]
        public async Task Books_And_InventoryReports_HandleNonUtcDateKinds(DateTimeKind kind)
        {
            var f = await SeedFixtureAsync();
            var ctx = CreateExecutionContext(f.CompanyId);
            using var db = GetDbContext(ctx);

            var cashAcc = new Account
            {
                CompanyId = f.CompanyId,
                AccountCode = $"CASH-{Guid.NewGuid().ToString()[..6]}",
                AccountName = "Main Cash",
                AccountGroup = "Cash-in-hand",
                IsActive = true
            };
            var bankAcc = new Account
            {
                CompanyId = f.CompanyId,
                AccountCode = $"BANK-{Guid.NewGuid().ToString()[..6]}",
                AccountName = "HDFC Bank",
                AccountGroup = "Bank Accounts",
                IsActive = true
            };
            var salesAcc = await db.Accounts.FirstAsync(a => a.CompanyId == f.CompanyId && a.AccountGroup == "Direct Incomes");
            db.Accounts.AddRange(cashAcc, bankAcc);
            await db.SaveChangesAsync();

            var dOpening = new DateTime(2026, 4, 2, 9, 0, 0, DateTimeKind.Utc);
            var dPeriod = new DateTime(2026, 4, 10, 14, 0, 0, DateTimeKind.Utc);

            db.Journals.AddRange(
                new Journal
                {
                    CompanyId = f.CompanyId,
                    FinancialYearId = f.FinancialYearId,
                    VoucherDate = dOpening,
                    VoucherType = "Receipt",
                    VoucherNo = $"RC-{f.CompanyId}-1",
                    Status = JournalStatus.Posted,
                    Lines = new List<JournalLine>
                    {
                        new() { AccountId = cashAcc.Id, Debit = 500m, Credit = 0m },
                        new() { AccountId = salesAcc.Id, Debit = 0m, Credit = 500m }
                    }
                },
                new Journal
                {
                    CompanyId = f.CompanyId,
                    FinancialYearId = f.FinancialYearId,
                    VoucherDate = dPeriod,
                    VoucherType = "Receipt",
                    VoucherNo = $"BK-{f.CompanyId}-1",
                    Status = JournalStatus.Posted,
                    Lines = new List<JournalLine>
                    {
                        new() { AccountId = bankAcc.Id, Debit = 1200m, Credit = 0m },
                        new() { AccountId = cashAcc.Id, Debit = 0m, Credit = 1200m }
                    }
                });

            var warehouse = new Warehouse
            {
                CompanyId = f.CompanyId,
                WarehouseName = "Main Depot",
                IsActive = true
            };
            db.Warehouses.Add(warehouse);
            await db.SaveChangesAsync();

            var product = await db.Products.SingleAsync(p => p.Id == f.ProductId);
            product.CurrentStock = 8m;
            product.ReorderLevel = 15m;
            product.IsStockItem = true;

            var purItem = await db.InvoiceItems
                .Include(ii => ii.Invoice)
                .FirstAsync(ii => ii.Invoice!.CompanyId == f.CompanyId && ii.Invoice.InvoiceType == "Purchase");
            var saleItem = await db.InvoiceItems
                .Include(ii => ii.Invoice)
                .FirstAsync(ii => ii.Invoice!.CompanyId == f.CompanyId && ii.Invoice.InvoiceType == "Sales");

            var layer = new InventoryLayer
            {
                CompanyId = f.CompanyId,
                FinancialYearId = f.FinancialYearId,
                ProductId = f.ProductId,
                WarehouseId = warehouse.Id,
                InvoiceItemId = purItem.Id,
                LayerDate = new DateTime(2026, 4, 10, 10, 0, 0, DateTimeKind.Utc),
                OriginalQty = 15m,
                RemainingQty = 8m,
                CostPrice = 60m
            };
            db.InventoryLayers.Add(layer);
            await db.SaveChangesAsync();

            db.FIFOAllocations.Add(new FIFOAllocation
            {
                CompanyId = f.CompanyId,
                InventoryLayerId = layer.Id,
                SaleInvoiceItemId = saleItem.Id,
                Quantity = 7m
            });
            await db.SaveChangesAsync();

            var from = new DateTime(2026, 4, 5, 0, 0, 0, kind);
            var to = new DateTime(2026, 4, 15, 0, 0, 0, kind);

            var booksService = new BooksService(db);
            var cashBook = await booksService.GetCashBookAsync(f.CompanyId, from, to, f.FinancialYearId, cashAcc.Id);
            Assert.Equal("Main Cash", cashBook.AccountName);
            Assert.Equal(500m, cashBook.OpeningBalance);
            Assert.Single(cashBook.Entries);
            Assert.Equal(-700m, cashBook.ClosingBalance);

            var bankBook = await booksService.GetBankBookAsync(f.CompanyId, from, to, f.FinancialYearId, bankAcc.Id);
            Assert.Equal("HDFC Bank", bankBook.AccountName);
            Assert.Equal(0m, bankBook.OpeningBalance);
            Assert.Single(bankBook.Entries);
            Assert.Equal(1200m, bankBook.ClosingBalance);

            var stockStatement = (await new StockStatementService(db).GetStockStatementAsync(f.CompanyId, from, to)).ToList();
            var stmtRow = Assert.Single(stockStatement);
            Assert.Equal(15m, stmtRow.InwardQty);
            Assert.Equal(11m, stmtRow.OutwardQty);
            Assert.Equal(4m, stmtRow.ClosingQty);

            var stockValuation = (await new StockValuationService(db).GetStockValuationAsync(f.CompanyId, to)).ToList();
            var valRow = Assert.Single(stockValuation);
            Assert.Equal(60m, valRow.AvgCostPrice);
            Assert.Equal(480m, valRow.TotalValue);

            var grossProfit = (await new ItemWiseGrossProfitService(db).GetItemWiseGrossProfitAsync(f.CompanyId, from, to)).ToList();
            var gpRow = Assert.Single(grossProfit);
            Assert.Equal(10m, gpRow.SaleQty);
            Assert.Equal(900m, gpRow.SaleValue);
            Assert.Equal(420m, gpRow.COGS);
            Assert.Equal(480m, gpRow.GrossProfit);
        }
    }
}
