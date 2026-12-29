using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Audit;
using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class Phase10PosRecurringApprovalsTests : PostgreSQLIntegrationTestBase
    {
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

        private static async Task<(Company company, FinancialYear fy, Warehouse wh)> SeedCompanyAsync(
            ApplicationDbContext db,
            int companyId)
        {
            var company = new Company
            {
                Id = companyId,
                CompanyName = $"Phase10 Co {companyId}",
                CompanyCode = $"P10{companyId}",
                GSTNo = "24AAAAA0000A1Z5",
                StateCode = "24",
                RegistrationType = RegistrationType.Regular,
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
                WarehouseName = "Main Counter",
                IsActive = true
            };
            db.Warehouses.Add(wh);

            var seeded = new[]
            {
                new Account { CompanyId = companyId, AccountCode = "EQT001", AccountName = "Capital Account", AccountGroup = "Capital Account", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST001", AccountName = "Cash", AccountGroup = "Cash-in-hand", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST002", AccountName = "Bank Account", AccountGroup = "Bank Accounts", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST003", AccountName = "Inventory", AccountGroup = "Current Assets", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST007", AccountName = "Input CGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST008", AccountName = "Input SGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST009", AccountName = "Input IGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA005", AccountName = "Output CGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA006", AccountName = "Output SGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA007", AccountName = "Output IGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC001", AccountName = "Sales", AccountGroup = "Direct Incomes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC002", AccountName = "Sales Return", AccountGroup = "Direct Incomes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP001", AccountName = "Purchase", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP006", AccountName = "COGS", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC003", AccountName = "Round Off", AccountGroup = "Indirect Expenses", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
            };
            db.Accounts.AddRange(seeded);
            await db.SaveChangesAsync();

            return (company, fy, wh);
        }

        [Fact]
        public async Task PosShift_SplitPaymentCheckout_And_CloseShift_ZReport_Work()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId, username: "cashier1", role: "Operator");
            using var db = GetDbContext(ctx);
            var (_, fy, wh) = await SeedCompanyAsync(db, companyId);

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "POS-TEA-1",
                ProductName = "Masala Tea 500g",
                HSNCode = "0902",
                Unit = "PKT",
                PurchasePrice = 300m,
                SalePrice = 500m,
                MRP = 590m,
                GSTPercent = 18m,
                IsStockItem = true,
                OpeningStock = 20m
            }, companyId);

            var seqSvc = new SequenceService(db);
            var lockSvc = new PeriodLockService(db);
            var auditSvc = new AuditService(db);
            var invSvc = new InvoiceService(db, seqSvc, lockSvc, auditSvc);
            var voucherSvc = new VoucherService(db, seqSvc, lockSvc);
            var posSvc = new PosService(db, invSvc, voucherSvc);

            // 1. Open Shift
            var opened = await posSvc.OpenShiftAsync(companyId, "cashier1", new OpenShiftRequestDto
            {
                OpeningCash = 1000m,
                Notes = "Morning Counter"
            });
            Assert.Equal("Open", opened.Status);
            Assert.Equal(1000m, opened.OpeningCash);
            Assert.Equal(1000m, opened.ExpectedCash);

            // Duplicate open shift must be blocked with HTTP 409 BusinessException
            var dupShiftEx = await Assert.ThrowsAsync<BusinessException>(() =>
                posSvc.OpenShiftAsync(companyId, "cashier1", new OpenShiftRequestDto { OpeningCash = 500m }));
            Assert.Equal(409, dupShiftEx.HttpStatusCode);
            Assert.Equal("POS_SHIFT_ALREADY_OPEN", dupShiftEx.ErrorCode);

            // 2. Split Payment Checkout (2 qty * 500 = 1000 + 18% GST = 1180)
            // Walk-in Cash Customer auto-created when PartyId is null; Cash 400 + UPI 780 = 1180
            var checkout = await posSvc.CheckoutAsync(companyId, "cashier1", new PosCheckoutRequestDto
            {
                PartyId = null,
                WarehouseId = wh.Id,
                FinancialYearId = fy.Id,
                InvoiceDate = new DateTime(2026, 7, 5, 10, 0, 0, DateTimeKind.Utc),
                IsTaxInclusive = false,
                CashAmount = 400m,
                UpiAmount = 780m,
                CardAmount = 0m,
                Items =
                [
                    new InvoiceItemCreateDto
                    {
                        ProductId = prodId,
                        Quantity = 2m,
                        Rate = 500m,
                        GSTPercent = 18m
                    }
                ]
            });

            Assert.Equal(1180m, checkout.Invoice.NetAmount);
            Assert.Equal("Walk-in Cash Customer", checkout.Invoice.PartyName);
            Assert.Equal(1, checkout.Shift.TotalSalesCount);
            Assert.Equal(400m, checkout.Shift.CashSalesTotal);
            Assert.Equal(780m, checkout.Shift.UpiSalesTotal);
            Assert.Equal(0m, checkout.Shift.CardSalesTotal);
            Assert.Equal(1400m, checkout.Shift.ExpectedCash);

            // Verify Party balance settled cleanly to 0.00
            var partySvc = new PartyService(db);
            var bal = await partySvc.GetPartyBalanceAsync(checkout.Invoice.PartyId, companyId);
            Assert.NotNull(bal);
            Assert.Equal(0m, bal!.ClosingBalance);

            // 3. Close Shift & verify Z-Report Variance + AuditLog
            var closed = await posSvc.CloseShiftAsync(companyId, "cashier1", new CloseShiftRequestDto
            {
                ActualCash = 1390m,
                Notes = "Short by 10"
            });

            Assert.Equal("Closed", closed.Status);
            Assert.NotNull(closed.ClosedAtUtc);
            Assert.Equal(1400m, closed.ExpectedCash);
            Assert.Equal(1390m, closed.ActualCash);
            Assert.Equal(-10m, closed.Variance);

            var activeAfterClose = await posSvc.GetActiveShiftAsync(companyId);
            Assert.Null(activeAfterClose);

            bool hasShiftAudit = await db.AuditLogs.AnyAsync(a =>
                a.CompanyId == companyId &&
                a.EntityType == "PosShift" &&
                a.EntityId == closed.Id &&
                a.Action == "Update PosShift");
            Assert.True(hasShiftAudit);
        }

        [Fact]
        public async Task RecurringInvoice_Create_And_RunNow_GeneratesInvoice_And_AdvancesNextRunDate()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId, username: "accountant1", role: "Accountant");
            using var db = GetDbContext(ctx);
            var (_, fy, wh) = await SeedCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var customer = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Retainer Client Pvt Ltd",
                PartyType = "Customer",
                RegistrationType = RegistrationType.Regular,
                GSTIN = "24AABCU9603R1ZM",
                StateCode = "24"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "AMC-01",
                ProductName = "Monthly ERP Maintenance",
                HSNCode = "9983",
                Unit = "SRV",
                PurchasePrice = 0m,
                SalePrice = 5000m,
                GSTPercent = 18m,
                IsStockItem = false
            }, companyId);

            var invSvc = new InvoiceService(db, new SequenceService(db), new PeriodLockService(db), new AuditService(db));
            var recSvc = new RecurringInvoiceService(db, invSvc);

            var startRunDate = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc);
            var created = await recSvc.CreateAsync(companyId, new RecurringInvoiceCreateDto
            {
                TemplateName = "Monthly Retainer AMC",
                PartyId = customer.Id,
                WarehouseId = wh.Id,
                Frequency = "Monthly",
                NextRunDate = startRunDate,
                IsTaxInclusive = false,
                Items =
                [
                    new InvoiceItemCreateDto
                    {
                        ProductId = prodId,
                        Quantity = 1m,
                        Rate = 5000m,
                        GSTPercent = 18m
                    }
                ]
            });

            Assert.Equal("Monthly", created.Frequency);
            Assert.Equal(startRunDate, created.NextRunDate);

            var runRes = await recSvc.RunNowAsync(created.Id, companyId, "accountant1");
            Assert.Equal("Sales", runRes.Invoice.InvoiceType);
            Assert.Equal(5900m, runRes.Invoice.NetAmount);
            Assert.NotNull(runRes.Invoice.JournalId);
            Assert.NotNull(runRes.Recurring.LastRunDate);
            Assert.Equal(new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc), runRes.Recurring.NextRunDate);

            var all = await recSvc.GetAllAsync(companyId);
            Assert.Single(all);

            await recSvc.DeleteAsync(created.Id, companyId);
            var afterDelete = await recSvc.GetAllAsync(companyId);
            Assert.Empty(afterDelete);
        }

        [Fact]
        public async Task ApprovalRequest_Create_Approve_And_Reject_WriteAuditLogs()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId, username: "operator1", role: "Admin");
            using var db = GetDbContext(ctx);
            await SeedCompanyAsync(db, companyId);

            var svc = new ApprovalService(db);

            var req1 = await svc.CreateAsync(companyId, "operator1", new ApprovalCreateDto
            {
                EntityType = "Invoice",
                EntityId = 101,
                Reason = "Special bulk discount 12%",
                Amount = 45000m
            });
            var req2 = await svc.CreateAsync(companyId, "operator1", new ApprovalCreateDto
            {
                EntityType = "Voucher",
                EntityId = 202,
                Reason = "Cash expense above ₹10,000",
                Amount = 14500m
            });

            var pending = await svc.GetApprovalsAsync(companyId, "Pending");
            Assert.Equal(2, pending.Count);

            var approved = await svc.ApproveAsync(req1.Id, companyId, "owner1", "Approved for festival stock");
            Assert.Equal("Approved", approved.Status);
            Assert.Equal("owner1", approved.ReviewedBy);
            Assert.NotNull(approved.ReviewedAtUtc);

            var rejected = await svc.RejectAsync(req2.Id, companyId, "owner1", "Use NEFT instead of cash");
            Assert.Equal("Rejected", rejected.Status);
            Assert.Equal("Use NEFT instead of cash", rejected.ReviewNotes);

            var remainingPending = await svc.GetApprovalsAsync(companyId, "Pending");
            Assert.Empty(remainingPending);

            var auditEntries = await db.AuditLogs
                .Where(a => a.CompanyId == companyId && a.EntityType == "ApprovalRequest" && a.Action == "Update ApprovalRequest")
                .ToListAsync();
            Assert.Equal(2, auditEntries.Count);
        }
    }
}
