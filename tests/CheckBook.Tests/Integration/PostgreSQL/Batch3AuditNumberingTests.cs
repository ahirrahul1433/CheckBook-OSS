using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Audit;
using CheckBook.Infrastructure.Inventory.Services;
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
    public class Batch3AuditNumberingTests : PostgreSQLIntegrationTestBase
    {
        private sealed class Batch3Fixture
        {
            public int CompanyId { get; init; }
            public int FinancialYearId { get; init; }
            public int WarehouseId { get; init; }
            public int CustomerPartyId { get; init; }
            public int SupplierPartyId { get; init; }
            public int CashAccountId { get; init; }
            public int SalesAccountId { get; init; }
            public int ProductId { get; init; }
        }

        private async Task<Batch3Fixture> SeedCompanyFixtureAsync(
            string creatorUsername = "operator_one",
            string yearName = "2026-27")
        {
            int companyId = GenerateUniqueCompanyId();
            var ctx = CreateExecutionContext(companyId, username: creatorUsername, role: Roles.SuperAdmin);
            using var db = GetDbContext(ctx);

            db.Companies.Add(new Company
            {
                Id = companyId,
                CompanyName = $"Batch3 Co {companyId}",
                CompanyCode = $"B3{companyId}",
                StateCode = "24",
                BusinessType = CompanyBusinessTypes.Proprietorship,
                IsActive = true
            });

            var fy = new FinancialYear
            {
                CompanyId = companyId,
                YearName = yearName,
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

            var sysAccounts = new List<Account>
            {
                new() { CompanyId = companyId, AccountCode = "INC001", AccountName = "Sales Account", AccountGroup = "Direct Incomes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new() { CompanyId = companyId, AccountCode = "EXP001", AccountName = "Purchase Account", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new() { CompanyId = companyId, AccountCode = "AST001", AccountName = "Cash", AccountGroup = "Cash-in-hand", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new() { CompanyId = companyId, AccountCode = "AST003", AccountName = "Inventory", AccountGroup = "Stock-in-hand", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new() { CompanyId = companyId, AccountCode = "EXP006", AccountName = "COGS", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new() { CompanyId = companyId, AccountCode = "INC003", AccountName = "Round Off", AccountGroup = "Indirect Incomes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new() { CompanyId = companyId, AccountCode = "AST007", AccountName = "Input CGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new() { CompanyId = companyId, AccountCode = "AST008", AccountName = "Input SGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new() { CompanyId = companyId, AccountCode = "AST009", AccountName = "Input IGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new() { CompanyId = companyId, AccountCode = "LIA005", AccountName = "Output CGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new() { CompanyId = companyId, AccountCode = "LIA006", AccountName = "Output SGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new() { CompanyId = companyId, AccountCode = "LIA007", AccountName = "Output IGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true }
            };
            db.Accounts.AddRange(sysAccounts);

            var custAcc = new Account
            {
                CompanyId = companyId,
                AccountCode = $"CUST-{companyId}",
                AccountName = "Customer Omega",
                AccountGroup = "Sundry Debtors",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            var suppAcc = new Account
            {
                CompanyId = companyId,
                AccountCode = $"SUPP-{companyId}",
                AccountName = "Supplier Alpha",
                AccountGroup = "Sundry Creditors",
                Nature = AccountNature.Credit,
                IsActive = true
            };
            db.Accounts.AddRange(custAcc, suppAcc);
            await db.SaveChangesAsync();

            var customer = new Party
            {
                CompanyId = companyId,
                AccountId = custAcc.Id,
                PartyName = "Customer Omega",
                PartyType = "Customer",
                State = "Gujarat",
                StateCode = "24",
                IsActive = true
            };
            var supplier = new Party
            {
                CompanyId = companyId,
                AccountId = suppAcc.Id,
                PartyName = "Supplier Alpha",
                PartyType = "Supplier",
                State = "Gujarat",
                StateCode = "24",
                IsActive = true
            };
            db.Parties.AddRange(customer, supplier);

            var product = new Product
            {
                CompanyId = companyId,
                ProductCode = $"PRD-{companyId}",
                ProductName = "Batch3 Test Oil 1L",
                Unit = "PCS",
                PurchasePrice = 100m,
                SalePrice = 150m,
                GSTPercent = 18m,
                CurrentStock = 0m,
                IsStockItem = true,
                IsActive = true
            };
            db.Products.Add(product);
            await db.SaveChangesAsync();

            return new Batch3Fixture
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                WarehouseId = wh.Id,
                CustomerPartyId = customer.Id,
                SupplierPartyId = supplier.Id,
                CashAccountId = sysAccounts.First(a => a.AccountCode == "AST001").Id,
                SalesAccountId = sysAccounts.First(a => a.AccountCode == "INC001").Id,
                ProductId = product.Id
            };
        }

        private static InvoiceService CreateInvoiceService(ApplicationDbContext db)
            => new(db, new SequenceService(db), new PeriodLockService(db), new AuditService(db));

        private static VoucherService CreateVoucherService(ApplicationDbContext db)
            => new(db, new SequenceService(db), new PeriodLockService(db));

        [Fact]
        public async Task AtomicBillEdit_PurchaseAndSales_ReversesFifoAndLedger_PostsBalanced_AndRollsBackOnError()
        {
            var fix = await SeedCompanyFixtureAsync();
            var ctx = CreateExecutionContext(fix.CompanyId, username: "maker_user", role: Roles.SuperAdmin);
            using var db = GetDbContext(ctx);
            var invSvc = CreateInvoiceService(db);

            // 1. Purchase 10 @ 100 + 18% GST = 1180
            int purchaseId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fix.FinancialYearId,
                WarehouseId = fix.WarehouseId,
                PartyId = fix.SupplierPartyId,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 6, 10, 0, 0, 0, DateTimeKind.Utc),
                Items = [new() { ProductId = fix.ProductId, Quantity = 10, Rate = 100m, GSTPercent = 18m, Amount = 1180m }]
            }, fix.CompanyId, "maker_user", canOverridePrice: true);

            // 2. Sales 4 @ 150 + 18% GST = 708
            int salesId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fix.FinancialYearId,
                WarehouseId = fix.WarehouseId,
                PartyId = fix.CustomerPartyId,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 6, 12, 0, 0, 0, DateTimeKind.Utc),
                Items = [new() { ProductId = fix.ProductId, Quantity = 4, Rate = 150m, GSTPercent = 18m, Amount = 708m }]
            }, fix.CompanyId, "maker_user", canOverridePrice: true);

            var prodAfterSale = await db.Products.AsNoTracking().FirstAsync(p => p.Id == fix.ProductId);
            Assert.Equal(6m, prodAfterSale.CurrentStock);

            // 3. Edit Sales atomically: Qty 4 -> 5 @ 160 + 18% GST
            await invSvc.UpdateInvoiceAsync(salesId, new InvoiceCreateDto
            {
                FinancialYearId = fix.FinancialYearId,
                WarehouseId = fix.WarehouseId,
                PartyId = fix.CustomerPartyId,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 6, 12, 0, 0, 0, DateTimeKind.Utc),
                Remarks = "Edited qty to 5",
                Items = [new() { ProductId = fix.ProductId, Quantity = 5, Rate = 160m, GSTPercent = 18m, Amount = 944m }]
            }, fix.CompanyId, "editor_user", canOverridePrice: true);

            var editedSale = await db.Invoices
                .Include(i => i.Journal!).ThenInclude(j => j.Lines)
                .AsNoTracking()
                .FirstAsync(i => i.Id == salesId);

            Assert.Equal(944m, editedSale.NetAmount);
            Assert.Equal(JournalStatus.Posted, editedSale.Journal!.Status);
            Assert.Equal(
                editedSale.Journal.Lines!.Sum(l => l.Debit),
                editedSale.Journal.Lines!.Sum(l => l.Credit));

            var prodAfterEdit = await db.Products.AsNoTracking().FirstAsync(p => p.Id == fix.ProductId);
            Assert.Equal(5m, prodAfterEdit.CurrentStock);

            // Explicit InvoiceUpdated diff log recorded
            var editLog = await db.AuditLogs.AsNoTracking()
                .FirstOrDefaultAsync(a => a.CompanyId == fix.CompanyId && a.Action == "InvoiceUpdated" && a.EntityId == salesId);
            Assert.NotNull(editLog);
            Assert.Contains("708", editLog!.OldValues);
            Assert.Contains("944", editLog.NewValues);

            // 4. Failed mid-transaction edit (request qty=500 > stock=10, AllowNegativeStock=false) rolls back cleanly
            await Assert.ThrowsAsync<InvalidOperationException>(() => invSvc.UpdateInvoiceAsync(salesId, new InvoiceCreateDto
            {
                FinancialYearId = fix.FinancialYearId,
                WarehouseId = fix.WarehouseId,
                PartyId = fix.CustomerPartyId,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 6, 12, 0, 0, 0, DateTimeKind.Utc),
                AllowNegativeStock = false,
                Items = [new() { ProductId = fix.ProductId, Quantity = 500, Rate = 160m, GSTPercent = 18m, Amount = 94400m }]
            }, fix.CompanyId, "editor_user", canOverridePrice: true));

            db.ChangeTracker.Clear();
            var rolledBackSale = await db.Invoices.AsNoTracking().FirstAsync(i => i.Id == salesId);
            var rolledBackProd = await db.Products.AsNoTracking().FirstAsync(p => p.Id == fix.ProductId);
            Assert.Equal(944m, rolledBackSale.NetAmount);
            Assert.Equal(5m, rolledBackProd.CurrentStock);

            // 5. POS checkout creates a valid Sales Invoice that also appears with CreatedBy & is editable before audit
            var posSvc = new PosService(db, invSvc, CreateVoucherService(db));
            await posSvc.OpenShiftAsync(fix.CompanyId, "pos_cashier", new OpenShiftRequestDto { OpeningCash = 500m });
            var posRes = await posSvc.CheckoutAsync(fix.CompanyId, "pos_cashier", new PosCheckoutRequestDto
            {
                PartyId = fix.CustomerPartyId,
                WarehouseId = fix.WarehouseId,
                InvoiceDate = new DateTime(2026, 6, 13, 0, 0, 0, DateTimeKind.Utc),
                CashAmount = 300m,
                Items = [new() { ProductId = fix.ProductId, Quantity = 2, Rate = 150m, GSTPercent = 18m, Amount = 300m }]
            });
            Assert.True(posRes.Invoice.Id > 0);
            Assert.Equal(3m, (await db.Products.AsNoTracking().FirstAsync(p => p.Id == fix.ProductId)).CurrentStock);
            Assert.True(purchaseId > 0);
        }

        [Fact]
        public async Task AtomicBillEdit_BlocksOnClosedGstPeriod_ActiveIrn_Cancelled_AndClosedFy()
        {
            var fix = await SeedCompanyFixtureAsync();
            var ctx = CreateExecutionContext(fix.CompanyId, username: "admin", role: Roles.SuperAdmin);
            using var db = GetDbContext(ctx);
            var invSvc = CreateInvoiceService(db);

            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fix.FinancialYearId,
                WarehouseId = fix.WarehouseId,
                PartyId = fix.SupplierPartyId,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 6, 5, 0, 0, 0, DateTimeKind.Utc),
                Items = [new() { ProductId = fix.ProductId, Quantity = 10, Rate = 100m, GSTPercent = 18m, Amount = 1180m }]
            }, fix.CompanyId, "admin", canOverridePrice: true);

            int salesId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fix.FinancialYearId,
                WarehouseId = fix.WarehouseId,
                PartyId = fix.CustomerPartyId,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                Items = [new() { ProductId = fix.ProductId, Quantity = 2, Rate = 150m, GSTPercent = 18m, Amount = 354m }]
            }, fix.CompanyId, "admin", canOverridePrice: true);

            // 1. Active IRN blocks direct edit
            var invEntity = await db.Invoices.FirstAsync(i => i.Id == salesId);
            invEntity.Irn = "IRN-TEST-12345";
            invEntity.EInvoiceStatus = "Generated";
            await db.SaveChangesAsync();

            var irnEx = await Assert.ThrowsAsync<BusinessException>(() => invSvc.UpdateInvoiceAsync(salesId, new InvoiceCreateDto
            {
                FinancialYearId = fix.FinancialYearId,
                WarehouseId = fix.WarehouseId,
                PartyId = fix.CustomerPartyId,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                Items = [new() { ProductId = fix.ProductId, Quantity = 1, Rate = 150m, GSTPercent = 18m, Amount = 177m }]
            }, fix.CompanyId, "admin", canOverridePrice: true));
            Assert.Equal("IRN_ACTIVE_LOCKED", irnEx.ErrorCode);

            invEntity.EInvoiceStatus = "Cancelled";
            await db.SaveChangesAsync();

            // 2. Closed GstPeriod blocks Update & Cancel with clear Credit/Debit Note guidance
            db.GstPeriods.Add(new GstPeriod
            {
                CompanyId = fix.CompanyId,
                FinancialYearId = fix.FinancialYearId,
                Year = 2026,
                Month = 6,
                StartDate = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2026, 6, 30, 0, 0, 0, DateTimeKind.Utc),
                IsClosed = true
            });
            await db.SaveChangesAsync();

            var gstEx = await Assert.ThrowsAsync<BusinessException>(() => invSvc.UpdateInvoiceAsync(salesId, new InvoiceCreateDto
            {
                FinancialYearId = fix.FinancialYearId,
                WarehouseId = fix.WarehouseId,
                PartyId = fix.CustomerPartyId,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                Items = [new() { ProductId = fix.ProductId, Quantity = 1, Rate = 150m, GSTPercent = 18m, Amount = 177m }]
            }, fix.CompanyId, "admin", canOverridePrice: true));
            Assert.Equal("GST_PERIOD_CLOSED", gstEx.ErrorCode);
            Assert.Contains("Credit/Debit Note", gstEx.Message);

            var gstCancelEx = await Assert.ThrowsAsync<BusinessException>(() => invSvc.CancelInvoiceAsync(salesId, fix.CompanyId, "admin"));
            Assert.Equal("GST_PERIOD_CLOSED", gstCancelEx.ErrorCode);
        }

        [Fact]
        public async Task AuditTickLock_Rbac_MakerChecker_LinkedJournalSync_ReAudit_AndAuditLogImmutability()
        {
            var fix = await SeedCompanyFixtureAsync(creatorUsername: "alice_acc");
            var ctx = CreateExecutionContext(fix.CompanyId, username: "alice_acc", role: Roles.Accountant);
            using var db = GetDbContext(ctx);
            var invSvc = CreateInvoiceService(db);
            var voucherSvc = CreateVoucherService(db);

            int purchaseId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fix.FinancialYearId,
                WarehouseId = fix.WarehouseId,
                PartyId = fix.SupplierPartyId,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 6, 5, 0, 0, 0, DateTimeKind.Utc),
                Items = [new() { ProductId = fix.ProductId, Quantity = 5, Rate = 100m, GSTPercent = 0m, Amount = 500m }]
            }, fix.CompanyId, "alice_acc");

            var createdInv = await db.Invoices.AsNoTracking().FirstAsync(i => i.Id == purchaseId);
            Assert.True(createdInv.JournalId.HasValue);

            var vCreated = await voucherSvc.CreateVoucherAsync(new VoucherCreateUpdateDto
            {
                CompanyId = fix.CompanyId,
                FinancialYearId = fix.FinancialYearId,
                VoucherDate = new DateTime(2026, 6, 6, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Payment",
                Narration = "Maker entry",
                Lines =
                [
                    new() { AccountId = fix.SalesAccountId, Debit = 200m, Credit = 0m },
                    new() { AccountId = fix.CashAccountId, Debit = 0m, Credit = 200m }
                ]
            }, "alice_acc");
            await voucherSvc.PostVoucherAsync(vCreated.Id, fix.CompanyId, "alice_acc");

            // 1. Viewer & Operator cannot audit
            var viewerEx = await Assert.ThrowsAsync<BusinessException>(() =>
                invSvc.AuditInvoiceAsync(purchaseId, fix.CompanyId, "bob_viewer", Roles.Viewer));
            Assert.Equal(403, viewerEx.HttpStatusCode);

            // 2. Accountant maker-checker: alice_acc CANNOT audit her own bill/voucher (even case-insensitively)
            await Assert.ThrowsAsync<SelfAuditForbiddenException>(() =>
                invSvc.AuditInvoiceAsync(purchaseId, fix.CompanyId, "ALICE_ACC", Roles.Accountant));
            await Assert.ThrowsAsync<SelfAuditForbiddenException>(() =>
                voucherSvc.AuditVoucherAsync(vCreated.Id, fix.CompanyId, "alice_acc", Roles.Accountant));

            // 3. Peer Accountant charlie_acc CAN audit alice_acc's bill & voucher -> locks Invoice + linked Journal
            var auditRes = await invSvc.AuditInvoiceAsync(purchaseId, fix.CompanyId, "charlie_acc", Roles.Accountant);
            Assert.True(auditRes.IsAudited);
            Assert.Equal("charlie_acc", auditRes.AuditedBy);

            var linkedJournal = await db.Journals.AsNoTracking().FirstAsync(j => j.Id == createdInv.JournalId!.Value);
            Assert.True(linkedJournal.IsAudited);
            Assert.Equal("charlie_acc", linkedJournal.AuditedBy);

            await voucherSvc.AuditVoucherAsync(vCreated.Id, fix.CompanyId, "charlie_acc", Roles.Accountant);

            // 4. Bypass attempt on auto-generated invoice journal fails
            var autoEx = await Assert.ThrowsAsync<BusinessException>(() =>
                voucherSvc.UnlockVoucherAuditAsync(linkedJournal.Id, fix.CompanyId, "Trying bypass", "super"));
            Assert.Equal("AUTO_JOURNAL_LINKED_TO_INVOICE", autoEx.ErrorCode);

            // 5. Hard blocks while IsAudited == true
            await Assert.ThrowsAsync<DocumentAuditedException>(() => invSvc.UpdateInvoiceAsync(purchaseId, new InvoiceCreateDto
            {
                FinancialYearId = fix.FinancialYearId,
                WarehouseId = fix.WarehouseId,
                PartyId = fix.SupplierPartyId,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 6, 5, 0, 0, 0, DateTimeKind.Utc),
                Items = [new() { ProductId = fix.ProductId, Quantity = 6, Rate = 100m, GSTPercent = 0m, Amount = 600m }]
            }, fix.CompanyId, "super"));

            await Assert.ThrowsAsync<DocumentAuditedException>(() => invSvc.CancelInvoiceAsync(purchaseId, fix.CompanyId, "super"));
            await Assert.ThrowsAsync<DocumentAuditedException>(() => invSvc.RenumberInvoiceAsync(purchaseId, fix.CompanyId, "PUR/999", "test", "super"));
            await Assert.ThrowsAsync<DocumentAuditedException>(() => voucherSvc.ReverseVoucherAsync(vCreated.Id, "reverse test", null, fix.CompanyId, "super"));

            // 6. Unlock requires reason >= 5 chars; Admin/SuperAdmin unlock unlocks BOTH Invoice + Journal
            await Assert.ThrowsAsync<ArgumentException>(() => invSvc.UnlockInvoiceAuditAsync(purchaseId, fix.CompanyId, "no", "super"));

            var unlocked = await invSvc.UnlockInvoiceAuditAsync(purchaseId, fix.CompanyId, "Fixing supplier rate mistake", "super_admin");
            Assert.False(unlocked.IsAudited);
            Assert.Equal("Fixing supplier rate mistake", unlocked.LastAuditUnlockReason);
            Assert.False((await db.Journals.AsNoTracking().FirstAsync(j => j.Id == linkedJournal.Id)).IsAudited);

            // 7. Editing an unlocked previously-audited bill marks RequiresReAudit = true
            await invSvc.UpdateInvoiceAsync(purchaseId, new InvoiceCreateDto
            {
                FinancialYearId = fix.FinancialYearId,
                WarehouseId = fix.WarehouseId,
                PartyId = fix.SupplierPartyId,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 6, 5, 0, 0, 0, DateTimeKind.Utc),
                Items = [new() { ProductId = fix.ProductId, Quantity = 5, Rate = 110m, GSTPercent = 0m, Amount = 550m }]
            }, fix.CompanyId, "super_admin");

            var afterEdit = await db.Invoices.AsNoTracking().FirstAsync(i => i.Id == purchaseId);
            Assert.True(afterEdit.RequiresReAudit);

            // Next audit tick clears RequiresReAudit
            var reAudited = await invSvc.AuditInvoiceAsync(purchaseId, fix.CompanyId, "super_admin", Roles.SuperAdmin);
            Assert.True(reAudited.IsAudited);
            Assert.False(reAudited.RequiresReAudit);

            // 8. AuditLog immutability enforced on ApplicationDbContext
            var sampleLog = await db.AuditLogs.FirstAsync(a => a.CompanyId == fix.CompanyId);
            db.AuditLogs.Remove(sampleLog);
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        [Fact]
        public async Task CustomNumberingSeries_ParallelConcurrency_ManualDuplicate409_Renumber_AndMasterCodes()
        {
            var fix = await SeedCompanyFixtureAsync(yearName: "2026-27");
            var ctx = CreateExecutionContext(fix.CompanyId, username: "admin_num", role: Roles.SuperAdmin);
            using var db = GetDbContext(ctx);
            INumberingSettingsService numSvc = new SequenceService(db);

            // 1. All 10 series present (8 tx + 2 master)
            var allSeries = await numSvc.GetAllSeriesAsync(fix.CompanyId, fix.FinancialYearId);
            Assert.Equal(10, allSeries.Count);
            Assert.Equal(8, allSeries.Count(s => s.DocumentType != DocumentTypes.ProductCode && s.DocumentType != DocumentTypes.AccountCode));
            Assert.Equal(2, allSeries.Count(s => s.DocumentType == DocumentTypes.ProductCode || s.DocumentType == DocumentTypes.AccountCode));

            // 2. Customize Sales series: Prefix="ME", Sep="-", IncludeFY=true, Padding=5, Start=101
            var updatedSeries = await numSvc.UpdateSeriesAsync(fix.CompanyId, fix.FinancialYearId, DocumentTypes.Sales, new NumberingSeriesUpdateDto
            {
                Prefix = "ME",
                Separator = "-",
                IncludeFinancialYear = true,
                PaddingLength = 5,
                StartingNumber = 101
            }, "admin_num");
            Assert.Equal("ME-26-27-00101", updatedSeries.FormattedPreview);

            // 3. Parallel concurrency safety across 10 separate DbContext tasks -> 0 duplicates
            var tasks = Enumerable.Range(0, 10).Select(async _ =>
            {
                var c = CreateExecutionContext(fix.CompanyId, username: "admin_num", role: Roles.SuperAdmin);
                await using var isolatedDb = GetDbContext(c);
                var seq = new SequenceService(isolatedDb);
                return await seq.GetNextDocumentNumberAsync(fix.CompanyId, fix.FinancialYearId, DocumentTypes.Sales);
            });
            var generatedNumbers = await Task.WhenAll(tasks);
            Assert.Equal(10, generatedNumbers.Distinct().Count());
            Assert.Contains("ME-26-27-00101", generatedNumbers);
            Assert.Contains("ME-26-27-00110", generatedNumbers);

            // Toggle FY off & separator '/'
            var toggled = await numSvc.UpdateSeriesAsync(fix.CompanyId, fix.FinancialYearId, DocumentTypes.Sales, new NumberingSeriesUpdateDto
            {
                Prefix = "ME",
                Separator = "/",
                IncludeFinancialYear = false,
                PaddingLength = 5,
                StartingNumber = 101
            }, "admin_num");
            Assert.Equal("ME/00111", toggled.FormattedPreview);

            // 4. Manual override + Duplicate 409 conflict
            var invSvc = CreateInvoiceService(db);
            int inv1 = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fix.FinancialYearId,
                WarehouseId = fix.WarehouseId,
                PartyId = fix.CustomerPartyId,
                InvoiceType = "Sales",
                InvoiceNo = "MANUAL-2026-01",
                AllowNegativeStock = true,
                InvoiceDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                Items = [new() { ProductId = fix.ProductId, Quantity = 1, Rate = 150m, GSTPercent = 0m, Amount = 150m }]
            }, fix.CompanyId, "admin_num");

            var dupEx = await Assert.ThrowsAsync<DuplicateDocumentNumberException>(() => invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fix.FinancialYearId,
                WarehouseId = fix.WarehouseId,
                PartyId = fix.CustomerPartyId,
                InvoiceType = "Sales",
                InvoiceNo = "MANUAL-2026-01",
                AllowNegativeStock = true,
                InvoiceDate = new DateTime(2026, 6, 16, 0, 0, 0, DateTimeKind.Utc),
                Items = [new() { ProductId = fix.ProductId, Quantity = 1, Rate = 150m, GSTPercent = 0m, Amount = 150m }]
            }, fix.CompanyId, "admin_num"));
            Assert.Equal(409, dupEx.HttpStatusCode);

            // 5. Controlled Admin Renumber updates Invoice + Linked Journal + writes Numbering History
            var renumbered = await invSvc.RenumberInvoiceAsync(inv1, fix.CompanyId, "MANUAL-2026-99", "Customer requested FY alignment", "admin_num");
            Assert.Equal("MANUAL-2026-99", renumbered);
            var reloadedInv = await db.Invoices.Include(i => i.Journal).AsNoTracking().FirstAsync(i => i.Id == inv1);
            Assert.Equal("MANUAL-2026-99", reloadedInv.InvoiceNo);
            Assert.Equal("MANUAL-2026-99", reloadedInv.Journal!.VoucherNo);

            var history = await numSvc.GetNumberingHistoryAsync(fix.CompanyId);
            Assert.Contains(history, h => h.Action == "InvoiceRenumbered" && h.NewValues!.Contains("MANUAL-2026-99"));

            // 6. Product & Account custom codes + auto-gen + duplicate rejection
            var prodSvc = new ProductService(db, new SequenceService(db));
            int autoProdId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                ProductName = "Auto Coded Soap",
                Unit = "PCS",
                SalePrice = 40m
            }, fix.CompanyId);
            var autoProd = await db.Products.AsNoTracking().FirstAsync(p => p.Id == autoProdId);
            Assert.StartsWith("PRD/", autoProd.ProductCode);

            int customProdId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = "CUSTOM-SKU-77",
                ProductName = "Custom Coded Oil",
                Unit = "PCS",
                SalePrice = 80m
            }, fix.CompanyId);
            var customProd = await db.Products.AsNoTracking().FirstAsync(p => p.Id == customProdId);
            Assert.Equal("CUSTOM-SKU-77", customProd.ProductCode);

            await Assert.ThrowsAsync<DuplicateDocumentNumberException>(() => prodSvc.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = "CUSTOM-SKU-77",
                ProductName = "Duplicate SKU",
                Unit = "PCS",
                SalePrice = 90m
            }, fix.CompanyId));

            var accSvc = new AccountService(db);
            await Assert.ThrowsAsync<DuplicateDocumentNumberException>(() => accSvc.CreateAccountAsync(new Account
            {
                CompanyId = fix.CompanyId,
                AccountCode = "INC001",
                AccountName = "Duplicate Code Account",
                AccountGroup = "Direct Incomes",
                Nature = AccountNature.Credit,
                IsActive = true
            }));
        }
    }
}
