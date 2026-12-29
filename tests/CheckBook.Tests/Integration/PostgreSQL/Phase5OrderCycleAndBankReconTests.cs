using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;
using CheckBook.API.Controllers.Accounting;
using CheckBook.API.Controllers.Sales;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class Phase5OrderCycleAndBankReconTests : PostgreSQLIntegrationTestBase
    {
        private static async Task<(Company company, FinancialYear fy, Warehouse wh, Account bankAccount)> SeedCompanyAsync(
            ApplicationDbContext db,
            int companyId)
        {
            var company = new Company
            {
                Id = companyId,
                CompanyName = $"Phase5 Co {companyId}",
                CompanyCode = $"P5{companyId}",
                GSTNo = "24AAAAA0000A1Z5",
                StateCode = "24",
                IsActive = true
            };
            db.Companies.Add(company);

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

            var wh = new Warehouse
            {
                CompanyId = companyId,
                WarehouseCode = "MAIN",
                WarehouseName = "Main Warehouse",
                IsActive = true
            };
            db.Warehouses.Add(wh);

            var bankAcc = new Account
            {
                CompanyId = companyId,
                AccountCode = "AST002",
                AccountName = "HDFC Bank Current",
                AccountGroup = "Bank Accounts",
                IsSystem = true,
                IsActive = true
            };

            var accounts = new[]
            {
                bankAcc,
                new Account { CompanyId = companyId, AccountCode = "INC001", AccountName = "Sales", AccountGroup = "Direct Incomes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC002", AccountName = "Sales Return", AccountGroup = "Direct Incomes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP001", AccountName = "Purchase", AccountGroup = "Direct Expenses", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP002", AccountName = "Purchase Return", AccountGroup = "Direct Expenses", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST003", AccountName = "Inventory", AccountGroup = "Current Assets", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP006", AccountName = "COGS", AccountGroup = "Direct Expenses", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST007", AccountName = "Input CGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST008", AccountName = "Input SGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST009", AccountName = "Input IGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA005", AccountName = "Output CGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA006", AccountName = "Output SGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA007", AccountName = "Output IGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC003", AccountName = "Round Off", AccountGroup = "Indirect Expenses", IsSystem = true, IsActive = true },
            };
            db.Accounts.AddRange(accounts);
            await db.SaveChangesAsync();

            return (company, fy, wh, bankAcc);
        }

        private static ClaimsPrincipal BuildPrincipal(int companyId, string role = Roles.Admin)
        {
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, "1"),
                new Claim(ClaimTypes.Name, "phase5tester"),
                new Claim(ClaimTypes.Role, role),
                new Claim("CompanyId", companyId.ToString())
            };
            return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        }

        private async Task<int> AllocateUniqueCompanyIdAsync()
        {
            var probeCtx = CreateExecutionContext(1);
            using var probeDb = GetDbContext(probeCtx);
            int candidate = new Random(Guid.NewGuid().GetHashCode()).Next(1000000, 9000000);
            while (await probeDb.Companies.IgnoreQueryFilters().AnyAsync(c => c.Id == candidate))
            {
                candidate++;
            }
            return candidate;
        }

        [Fact]
        public async Task Quotation_Create_And_ConvertToInvoice_PostsSalesInvoice_DeductsStock_And_BlocksSecondConversion()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, wh, _) = await SeedCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var cust = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Kiran Retail Mart",
                PartyType = "Customer",
                RegistrationType = RegistrationType.Unregistered,
                StateCode = "24"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "OIL-1L",
                ProductName = "Groundnut Oil 1L",
                HSNCode = "1508",
                Unit = "PCS",
                PurchasePrice = 150m,
                SalePrice = 200m,
                GSTPercent = 5m,
                OpeningStock = 25m
            }, companyId);

            var seqSvc = new SequenceService(db);
            var invSvc = new InvoiceService(db, seqSvc, new PostgresFakePeriodLockService(), new CheckBook.Tests.Unit.Services.MockAuditService());
            var orderSvc = new TradeOrderService(db, seqSvc, invSvc);
            var controller = new TradeOrderController(orderSvc)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = BuildPrincipal(companyId) }
                }
            };

            // 1. Create Quotation -> no stock change, no invoice posted
            var createRes = await controller.CreateOrder(new TradeOrderCreateUpdateDto
            {
                FinancialYearId = fy.Id,
                OrderType = "Quotation",
                OrderDate = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
                ValidUntilDate = new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc),
                PartyId = cust.Id,
                WarehouseId = wh.Id,
                Status = "Confirmed",
                Notes = "Festive quote",
                Items = new List<TradeOrderItemCreateDto>
                {
                    new() { ProductId = prodId, Quantity = 5m, Rate = 200m, GSTPercent = 5m }
                }
            });
            var createdObj = Assert.IsType<CreatedAtActionResult>(createRes.Result);
            var quote = Assert.IsType<TradeOrderDto>(createdObj.Value);
            Assert.StartsWith("QTN-", quote.OrderNo);
            Assert.Equal("Confirmed", quote.Status);
            Assert.Equal(1050m, quote.NetAmount);

            var prodBefore = await db.Products.AsNoTracking().FirstAsync(p => p.Id == prodId);
            Assert.Equal(25m, prodBefore.CurrentStock);

            // 2. Convert to Sales Invoice
            var convertRes = await controller.ConvertToInvoice(quote.Id, new ConvertOrderToInvoiceRequestDto
            {
                InvoiceDate = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc),
                PaymentMode = "Credit"
            });
            var okConv = Assert.IsType<OkObjectResult>(convertRes.Result);
            var convPayload = Assert.IsType<ConvertOrderToInvoiceResponseDto>(okConv.Value);

            Assert.Equal("Converted", convPayload.Order.Status);
            Assert.NotNull(convPayload.Order.ConvertedInvoiceId);
            Assert.Equal("Sales", convPayload.Invoice.InvoiceType);
            Assert.Equal(1050m, convPayload.Invoice.NetAmount);

            var prodAfter = await db.Products.AsNoTracking().FirstAsync(p => p.Id == prodId);
            Assert.Equal(20m, prodAfter.CurrentStock);

            // 3. Second conversion & editing Converted order must be rejected
            var secondConv = await controller.ConvertToInvoice(quote.Id, new ConvertOrderToInvoiceRequestDto());
            Assert.IsType<BadRequestObjectResult>(secondConv.Result);

            var editConverted = await controller.UpdateOrder(quote.Id, new TradeOrderCreateUpdateDto
            {
                FinancialYearId = fy.Id,
                OrderType = "Quotation",
                OrderDate = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = cust.Id,
                Items = new List<TradeOrderItemCreateDto>
                {
                    new() { ProductId = prodId, Quantity = 2m, Rate = 200m, GSTPercent = 5m }
                }
            });
            Assert.IsType<BadRequestObjectResult>(editConverted.Result);

            // 4. Create & Cancel another Draft order, verify hidden by default
            var draftRes = await controller.CreateOrder(new TradeOrderCreateUpdateDto
            {
                FinancialYearId = fy.Id,
                OrderType = "SalesOrder",
                OrderDate = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc),
                PartyId = cust.Id,
                Items = new List<TradeOrderItemCreateDto>
                {
                    new() { ProductId = prodId, Quantity = 1m, Rate = 200m, GSTPercent = 5m }
                }
            });
            var draftOrder = Assert.IsType<TradeOrderDto>(Assert.IsType<CreatedAtActionResult>(draftRes.Result).Value);
            Assert.StartsWith("SO-", draftOrder.OrderNo);

            await controller.CancelOrder(draftOrder.Id);
            var activeOrders = Assert.IsType<List<TradeOrderDto>>(Assert.IsType<OkObjectResult>((await controller.GetOrders(includeCancelled: false)).Result).Value);
            Assert.DoesNotContain(activeOrders, o => o.Id == draftOrder.Id);
            var allOrders = Assert.IsType<List<TradeOrderDto>>(Assert.IsType<OkObjectResult>((await controller.GetOrders(includeCancelled: true)).Result).Value);
            Assert.Contains(allOrders, o => o.Id == draftOrder.Id && o.IsCancelled);
        }

        [Fact]
        public async Task PurchaseOrder_Create_And_ConvertToInvoice_CreatesPurchaseBill_And_IncreasesStock()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, wh, _) = await SeedCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var sup = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Saurashtra Oil Suppliers",
                PartyType = "Supplier",
                RegistrationType = RegistrationType.Unregistered,
                StateCode = "24"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "TIN-15K",
                ProductName = "Cottonseed Oil 15Kg",
                HSNCode = "1512",
                Unit = "TIN",
                PurchasePrice = 1800m,
                SalePrice = 2100m,
                GSTPercent = 5m,
                OpeningStock = 10m
            }, companyId);

            var seqSvc = new SequenceService(db);
            var invSvc = new InvoiceService(db, seqSvc, new PostgresFakePeriodLockService(), new CheckBook.Tests.Unit.Services.MockAuditService());
            var orderSvc = new TradeOrderService(db, seqSvc, invSvc);

            var po = await orderSvc.CreateOrderAsync(new TradeOrderCreateUpdateDto
            {
                FinancialYearId = fy.Id,
                OrderType = "PurchaseOrder",
                OrderDate = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = sup.Id,
                WarehouseId = wh.Id,
                Status = "Confirmed",
                Items = new List<TradeOrderItemCreateDto>
                {
                    new() { ProductId = prodId, Quantity = 12m, Rate = 1800m, GSTPercent = 5m }
                }
            }, companyId, "tester");

            Assert.StartsWith("PO-", po.OrderNo);

            var conv = await orderSvc.ConvertToInvoiceAsync(po.Id, new ConvertOrderToInvoiceRequestDto
            {
                InvoiceDate = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc),
                PaymentMode = "Credit"
            }, companyId, "tester");

            Assert.Equal("Converted", conv.Order.Status);
            Assert.Equal("Purchase", conv.Invoice.InvoiceType);
            Assert.Equal(22680m, conv.Invoice.NetAmount);

            var prodAfter = await db.Products.AsNoTracking().FirstAsync(p => p.Id == prodId);
            Assert.Equal(22m, prodAfter.CurrentStock);
        }

        [Fact]
        public async Task BankStatementRecon_ImportsCsv_DetectsMatches_And_CommitsVouchersAndReconciliations()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, wh, bankAcc) = await SeedCompanyAsync(db, companyId);

            var miscExpense = new Account
            {
                CompanyId = companyId,
                AccountCode = "EXP-MISC",
                AccountName = "Bank Charges",
                AccountGroup = "Indirect Expenses",
                IsActive = true
            };
            db.Accounts.Add(miscExpense);
            await db.SaveChangesAsync();

            var partySvc = new PartyService(db);
            var cust = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Patel Provision Store",
                PartyType = "Customer",
                RegistrationType = RegistrationType.Unregistered,
                StateCode = "24"
            }, "tester");

            var sup = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Khodiyar Oil Mill",
                PartyType = "Supplier",
                RegistrationType = RegistrationType.Unregistered,
                StateCode = "24"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "GHEE-1L",
                ProductName = "Cow Ghee 1L",
                HSNCode = "0405",
                Unit = "PCS",
                PurchasePrice = 400m,
                SalePrice = 500m,
                GSTPercent = 0m,
                OpeningStock = 50m
            }, companyId);

            var seqSvc = new SequenceService(db);
            var periodLock = new PostgresFakePeriodLockService();
            var invSvc = new InvoiceService(db, seqSvc, periodLock, new CheckBook.Tests.Unit.Services.MockAuditService());
            var voucherSvc = new VoucherService(db, seqSvc, periodLock);

            // Open Sales Invoice (5000) and Purchase Invoice (3200)
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                WarehouseId = wh.Id,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = cust.Id,
                Items = new List<InvoiceItemCreateDto>
                {
                    new() { ProductId = prodId, Quantity = 10m, Rate = 500m, GSTPercent = 0m }
                }
            }, companyId, "tester");

            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                WarehouseId = wh.Id,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = sup.Id,
                Items = new List<InvoiceItemCreateDto>
                {
                    new() { ProductId = prodId, Quantity = 8m, Rate = 400m, GSTPercent = 0m }
                }
            }, companyId, "tester");

            // Existing unreconciled posted Payment Voucher of 1500 touching bankAcc
            var existingDraft = await voucherSvc.CreateVoucherAsync(new VoucherCreateUpdateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                VoucherDate = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Payment",
                Narration = "Bank Charges NEFT",
                Lines = new List<VoucherLineDto>
                {
                    new() { AccountId = miscExpense.Id, Debit = 1500m, Credit = 0m },
                    new() { AccountId = bankAcc.Id, Debit = 0m, Credit = 1500m }
                }
            }, "tester");
            var postedExisting = await voucherSvc.PostVoucherAsync(existingDraft.Id, companyId, "tester");

            var csv = new StringBuilder();
            csv.AppendLine("Txn Date,Description,Ref No,Withdrawal,Deposit,Balance");
            csv.AppendLine("03/12/2026,NEFT OUT BANK CHARGES,UTR1001,1500.00,,48500.00");
            csv.AppendLine("03/12/2026,UPI CR PATEL PROVISION STORE,UTR1002,,5000.00,53500.00");
            csv.AppendLine("03/12/2026,IMPS DR KHODIYAR OIL MILL,UTR1003,3200.00,,50300.00");
            csv.AppendLine("03/12/2026,UNKNOWN ATM WITHDRAWAL,ATM09,250.00,,50050.00");

            var reconSvc = new BankStatementReconService(db, voucherSvc);
            var controller = new BankReconciliationController(new BankReconciliationService(db), reconSvc)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = BuildPrincipal(companyId) }
                }
            };

            var importAction = await controller.ImportStatement(new BankStatementImportRequestDto
            {
                BankAccountId = bankAcc.Id,
                FileName = "hdfc_dec.csv",
                ContentBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(csv.ToString()))
            });
            var preview = Assert.IsType<BankStatementReconPreviewDto>(Assert.IsType<OkObjectResult>(importAction.Result).Value);

            Assert.Equal(4, preview.TotalLines);
            Assert.Equal(1, preview.MatchedVouchers);
            Assert.Equal(1, preview.SuggestedReceipts);
            Assert.Equal(1, preview.SuggestedPayments);
            Assert.Equal(1, preview.Unmatched);

            var matchedLine = preview.Lines.First(l => l.MatchStatus == "MatchedVoucher");
            Assert.Equal(postedExisting.Id, matchedLine.MatchedJournalId);

            var receiptLine = preview.Lines.First(l => l.MatchStatus == "SuggestedReceipt");
            Assert.Equal(cust.Id, receiptLine.SuggestedPartyId);
            Assert.Equal(cust.AccountId, receiptLine.SuggestedAccountId);

            var paymentLine = preview.Lines.First(l => l.MatchStatus == "SuggestedPayment");
            Assert.Equal(sup.Id, paymentLine.SuggestedPartyId);
            Assert.Equal(sup.AccountId, paymentLine.SuggestedAccountId);

            // Commit the 3 matched/suggested lines
            var commitItems = new List<BankStatementCommitItemDto>
            {
                new()
                {
                    TxnDate = matchedLine.TxnDate,
                    Narration = matchedLine.Narration,
                    Reference = matchedLine.Reference,
                    Debit = matchedLine.Debit,
                    Credit = matchedLine.Credit,
                    MatchStatus = matchedLine.MatchStatus,
                    MatchedJournalId = matchedLine.MatchedJournalId
                },
                new()
                {
                    TxnDate = receiptLine.TxnDate,
                    Narration = receiptLine.Narration,
                    Reference = receiptLine.Reference,
                    Debit = receiptLine.Debit,
                    Credit = receiptLine.Credit,
                    MatchStatus = receiptLine.MatchStatus,
                    SelectedAccountId = receiptLine.SuggestedAccountId,
                    SelectedInvoiceId = receiptLine.SuggestedInvoiceId
                },
                new()
                {
                    TxnDate = paymentLine.TxnDate,
                    Narration = paymentLine.Narration,
                    Reference = paymentLine.Reference,
                    Debit = paymentLine.Debit,
                    Credit = paymentLine.Credit,
                    MatchStatus = paymentLine.MatchStatus,
                    SelectedAccountId = paymentLine.SuggestedAccountId,
                    SelectedInvoiceId = paymentLine.SuggestedInvoiceId
                }
            };

            var commitAction = await controller.CommitMatches(new BankStatementCommitRequestDto
            {
                BankAccountId = bankAcc.Id,
                Items = commitItems
            });
            var commitRes = Assert.IsType<BankStatementCommitResponseDto>(Assert.IsType<OkObjectResult>(commitAction.Result).Value);

            Assert.Equal(1, commitRes.ReconciledCount);
            Assert.Equal(2, commitRes.VouchersCreatedCount);

            var reloadedExisting = await db.Journals.AsNoTracking().FirstAsync(j => j.Id == postedExisting.Id);
            Assert.True(reloadedExisting.IsReconciled);
            Assert.NotNull(reloadedExisting.ClearingDate);

            var postedReceipts = await db.Journals.AsNoTracking()
                .Where(j => j.CompanyId == companyId && j.VoucherType == "Receipt" && j.Status == JournalStatus.Posted)
                .ToListAsync();
            Assert.Single(postedReceipts);
            Assert.True(postedReceipts[0].IsReconciled);
        }
    }
}
