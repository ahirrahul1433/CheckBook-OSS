using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.API.Controllers.Masters;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class VoucherBulkImportTests
    {
        private static (ApplicationDbContext Db, VoucherBulkImportService Service) CreateContextAndService(string dbName)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(dbName)
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var db = new ApplicationDbContext(options, new MockCurrentUserService { CompanyId = 1 });
            var voucherService = new VoucherService(db, new MockSequenceService(), new MockPeriodLockService());
            var service = new VoucherBulkImportService(db, voucherService);
            return (db, service);
        }

        private static async Task SeedMastersAsync(ApplicationDbContext db)
        {
            db.Companies.Add(new Company
            {
                Id = 1,
                CompanyName = "Demo Traders",
                StateCode = "24",
                IsActive = true
            });

            db.FinancialYears.Add(new FinancialYear
            {
                Id = 10,
                CompanyId = 1,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            });

            db.FinancialYears.Add(new FinancialYear
            {
                Id = 11,
                CompanyId = 1,
                YearName = "2025-26",
                StartDate = new DateTime(2025, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2026, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = false,
                IsClosed = true
            });

            db.Accounts.AddRange(
                new Account { Id = 101, CompanyId = 1, AccountCode = "BANK-HDFC", AccountName = "HDFC Bank", AccountGroup = "Bank Accounts", Nature = AccountNature.Debit, IsActive = true },
                new Account { Id = 102, CompanyId = 1, AccountCode = "CASH-MAIN", AccountName = "Cash-in-Hand", AccountGroup = "Cash-in-hand", Nature = AccountNature.Debit, IsActive = true },
                new Account { Id = 103, CompanyId = 1, AccountCode = "EXP-RENT", AccountName = "Office Rent Expense", AccountGroup = "Indirect Expenses", Nature = AccountNature.Debit, IsActive = true },
                new Account { Id = 104, CompanyId = 1, AccountCode = "PARTY-ABC", AccountName = "ABC Distributors", AccountGroup = "Sundry Debtors", Nature = AccountNature.Debit, IsActive = true },
                new Account { Id = 105, CompanyId = 1, AccountCode = "PARTY-XYZ", AccountName = "XYZ Traders", AccountGroup = "Sundry Creditors", Nature = AccountNature.Credit, IsActive = true },
                new Account { Id = 106, CompanyId = 1, AccountCode = "INACTIVE", AccountName = "Old Closed Bank", AccountGroup = "Bank Accounts", Nature = AccountNature.Debit, IsActive = false }
            );

            db.Parties.Add(new Party
            {
                Id = 201,
                CompanyId = 1,
                AccountId = 104,
                PartyName = "ABC Distributors Pvt Ltd",
                PartyType = "Customer",
                AccountGroup = "Sundry Debtors",
                IsActive = true
            });

            db.PartyAliases.Add(new PartyAlias
            {
                Id = 301,
                CompanyId = 1,
                PartyId = 201,
                AliasName = "ABC DIST",
                NormalizedAlias = "abcdist",
                SourceTag = "Import"
            });

            await db.SaveChangesAsync();
        }

        [Fact]
        public async Task ParseCsv_IgnoresTotalRows_ResolvesAccountsAndAliases_AndSupportsMultipleDateFormats()
        {
            var (db, service) = CreateContextAndService(nameof(ParseCsv_IgnoresTotalRows_ResolvesAccountsAndAliases_AndSupportsMultipleDateFormats));
            await SeedMastersAsync(db);

            var csv =
                "Date,VoucherType,From Account (Credit),To Account (Debit),Amount (₹),UTR / Ref No,InstrumentType,Narration\n" +
                "10/04/2026,,hdfc bank,cash-in-hand,\"25,000.00\",UTR-001,NEFT,Cash withdrawal\n" +
                "2026-04-12,Receipt,ABC DIST,HDFC Bank,15000,UPI-998,UPI,Received via alias\n" +
                "15-04-2026,Payment,Cash-in-Hand,Office Rent Expense,8000,,Cash,Rent paid\n" +
                "18 Apr 2026,Journal,XYZ Traders,Office Rent Expense,2500,JV-01,,Adjustment\n" +
                "TOTAL,,,,\"50,500.00\",,,\n" +
                ",GRAND TOTAL,,,\"50,500.00\",,,\n";

            var result = await service.ParseAsync(1, Encoding.UTF8.GetBytes(csv), "vouchers.csv", "text/csv");

            Assert.Equal("CSV", result.DetectedFormat);
            Assert.Equal(4, result.TotalRows);
            Assert.Equal(4, result.ValidRows);
            Assert.Equal(0, result.ErrorRows);
            Assert.Equal(0, result.DuplicateRows);
            Assert.Equal(50500m, result.TotalAmount);

            Assert.Equal("Contra", result.Rows[0].VoucherType);
            Assert.Equal(101, result.Rows[0].CreditAccountId);
            Assert.Equal(102, result.Rows[0].DebitAccountId);
            Assert.Equal(new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc), result.Rows[0].VoucherDate);

            Assert.Equal("Receipt", result.Rows[1].VoucherType);
            Assert.Equal(104, result.Rows[1].CreditAccountId); // resolved via PartyAlias "ABC DIST"
            Assert.Equal(101, result.Rows[1].DebitAccountId);
            Assert.Equal(new DateTime(2026, 4, 12, 0, 0, 0, DateTimeKind.Utc), result.Rows[1].VoucherDate);

            Assert.Equal("Payment", result.Rows[2].VoucherType);
            Assert.Equal(102, result.Rows[2].CreditAccountId);
            Assert.Equal(103, result.Rows[2].DebitAccountId);

            Assert.Equal("Journal", result.Rows[3].VoucherType);
            Assert.Equal(105, result.Rows[3].CreditAccountId);
            Assert.Equal(103, result.Rows[3].DebitAccountId);
        }

        [Fact]
        public async Task ParseXlsx_HandlesExcelDatesSerialDatesAndTrailingGrandTotal()
        {
            var (db, service) = CreateContextAndService(nameof(ParseXlsx_HandlesExcelDatesSerialDatesAndTrailingGrandTotal));
            await SeedMastersAsync(db);

            using var wb = new XLWorkbook();
            var ws = wb.AddWorksheet("Vouchers");
            ws.Cell(1, 1).Value = "VoucherDate";
            ws.Cell(1, 2).Value = "FromAccount";
            ws.Cell(1, 3).Value = "ToAccount";
            ws.Cell(1, 4).Value = "Amount";
            ws.Cell(1, 5).Value = "Reference";
            ws.Cell(1, 6).Value = "InstrumentType";

            // Native Excel DateTime cell
            ws.Cell(2, 1).Value = new DateTime(2026, 5, 1);
            ws.Cell(2, 2).Value = "HDFC Bank";
            ws.Cell(2, 3).Value = "Cash-in-Hand";
            ws.Cell(2, 4).Value = 10000;
            ws.Cell(2, 5).Value = "IMPS-501";
            ws.Cell(2, 6).Value = "IMPS";

            // Numeric Excel serial date (May 2, 2026)
            ws.Cell(3, 1).Value = new DateTime(2026, 5, 2).ToOADate();
            ws.Cell(3, 2).Value = "Cash-in-Hand";
            ws.Cell(3, 3).Value = "HDFC Bank";
            ws.Cell(3, 4).Value = 4500;
            ws.Cell(3, 5).Value = "DEP-502";
            ws.Cell(3, 6).Value = "Cash";

            // Trailing summary row
            ws.Cell(4, 1).Value = "GRAND TOTAL";
            ws.Cell(4, 4).Value = 14500;

            using var ms = new MemoryStream();
            wb.SaveAs(ms);

            var result = await service.ParseAsync(
                1,
                ms.ToArray(),
                "contra.xlsx",
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");

            Assert.Equal("Excel", result.DetectedFormat);
            Assert.Equal(2, result.TotalRows);
            Assert.Equal(2, result.ValidRows);
            Assert.Equal(14500m, result.TotalAmount);
            Assert.Equal("Contra", result.Rows[0].VoucherType);
            Assert.Equal(new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc), result.Rows[0].VoucherDate);
            Assert.Equal(new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc), result.Rows[1].VoucherDate);
        }

        [Fact]
        public async Task ParseCsv_FlagsValidationErrors_SameAccount_ZeroAmount_UnknownAccount_AndOutOfFyDate()
        {
            var (db, service) = CreateContextAndService(nameof(ParseCsv_FlagsValidationErrors_SameAccount_ZeroAmount_UnknownAccount_AndOutOfFyDate));
            await SeedMastersAsync(db);

            var csv =
                "Date,VoucherType,From Account (Credit),To Account (Debit),Amount,Narration\n" +
                "10/04/2026,Contra,HDFC Bank,HDFC Bank,1000,Same account\n" +
                "10/04/2026,Payment,Cash-in-Hand,Office Rent Expense,0,Zero amount\n" +
                "10/04/2026,Payment,Cash-in-Hand,Unknown Ledger,500,Unknown account\n" +
                "15/02/2026,Contra,HDFC Bank,Cash-in-Hand,1200,Closed/out of FY\n" +
                "10/04/2026,Contra,Old Closed Bank,Cash-in-Hand,750,Inactive account\n";

            var result = await service.ParseAsync(1, Encoding.UTF8.GetBytes(csv), "errors.csv", "text/csv", financialYearId: 10);

            Assert.Equal(5, result.TotalRows);
            Assert.Equal(0, result.ValidRows);
            Assert.Equal(5, result.ErrorRows);

            Assert.Contains("cannot be the same", result.Rows[0].ValidationError, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("greater than 0", result.Rows[1].ValidationError, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("could not be resolved", result.Rows[2].ValidationError, StringComparison.OrdinalIgnoreCase);
            Assert.Null(result.Rows[2].DebitAccountId);
            Assert.Contains("outside the selected Financial Year", result.Rows[3].ValidationError, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("could not be resolved", result.Rows[4].ValidationError, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task ParseAndCommit_DetectsDuplicateInstrumentNo_AndRespectsSkipDuplicatesToggle()
        {
            var (db, service) = CreateContextAndService(nameof(ParseAndCommit_DetectsDuplicateInstrumentNo_AndRespectsSkipDuplicatesToggle));
            await SeedMastersAsync(db);

            db.Journals.AddRange(
                new Journal
                {
                    Id = 500,
                    CompanyId = 1,
                    FinancialYearId = 10,
                    VoucherDate = new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Contra",
                    VoucherNo = "CON-001",
                    Narration = "Existing transfer",
                    InstrumentNo = "UTR-EXIST-1",
                    Status = JournalStatus.Posted
                },
                new Journal
                {
                    Id = 501,
                    CompanyId = 1,
                    FinancialYearId = 10,
                    VoucherDate = new DateTime(2026, 4, 6, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Payment",
                    VoucherNo = "PMT-001",
                    Narration = "Paid via Ref UTR-NARR-2",
                    Status = JournalStatus.Posted
                },
                new Journal
                {
                    Id = 502,
                    CompanyId = 1,
                    FinancialYearId = 10,
                    VoucherDate = new DateTime(2026, 4, 7, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Contra",
                    VoucherNo = "CON-002",
                    Narration = "Reversed entry",
                    InstrumentNo = "UTR-REVERSED-3",
                    Status = JournalStatus.Reversed
                });
            await db.SaveChangesAsync();

            var csv =
                "Date,VoucherType,From Account (Credit),To Account (Debit),Amount,UTR / Ref No\n" +
                "10/04/2026,Contra,HDFC Bank,Cash-in-Hand,5000,utr-exist-1\n" +
                "11/04/2026,Payment,Cash-in-Hand,Office Rent Expense,2000,UTR-NARR-2\n" +
                "12/04/2026,Contra,HDFC Bank,Cash-in-Hand,3000,UTR-REVERSED-3\n" +
                "13/04/2026,Contra,HDFC Bank,Cash-in-Hand,4000,UTR-FRESH-4\n" +
                "14/04/2026,Contra,HDFC Bank,Cash-in-Hand,4000,UTR-FRESH-4\n";

            var parsed = await service.ParseAsync(1, Encoding.UTF8.GetBytes(csv), "dups.csv", "text/csv");

            Assert.Equal(5, parsed.TotalRows);
            Assert.Equal(2, parsed.DuplicateRows); // UTR-EXIST-1 and second UTR-FRESH-4 (UTR-NARR-2 in narration is NOT flagged)
            Assert.Equal(3, parsed.ValidRows);     // UTR-NARR-2, UTR-REVERSED-3, and first UTR-FRESH-4
            Assert.True(parsed.Rows[0].IsDuplicate);
            Assert.False(parsed.Rows[1].IsDuplicate);
            Assert.False(parsed.Rows[2].IsDuplicate);
            Assert.False(parsed.Rows[3].IsDuplicate);
            Assert.True(parsed.Rows[4].IsDuplicate);

            // Commit with SkipDuplicates = true -> 3 non-duplicate rows imported
            var skipRes = await service.CommitAsync(1, "accountant", new VoucherBulkCommitRequestDto
            {
                AutoPost = true,
                SkipDuplicates = true,
                FileName = "dups.csv",
                Rows = parsed.Rows
            });

            Assert.Equal(3, skipRes.ImportedCount);
            Assert.Equal(3, skipRes.PostedCount);
            Assert.Equal(2, skipRes.SkippedCount);

            // Override SkipDuplicates = false on a duplicate row -> commits cleanly
            var overrideRes = await service.CommitAsync(1, "accountant", new VoucherBulkCommitRequestDto
            {
                AutoPost = true,
                SkipDuplicates = false,
                FileName = "dups-override.csv",
                Rows = new List<VoucherBulkImportRowDto> { parsed.Rows[0] }
            });

            Assert.Equal(1, overrideRes.ImportedCount);
            Assert.Equal(1, overrideRes.PostedCount);
            Assert.Equal(0, overrideRes.SkippedCount);
        }

        [Fact]
        public async Task CommitAsync_CreatesBalancedDoubleEntryVouchers_LogsImportBatch_AndSupportsDraftAndManualAccountOverride()
        {
            var (db, service) = CreateContextAndService(nameof(CommitAsync_CreatesBalancedDoubleEntryVouchers_LogsImportBatch_AndSupportsDraftAndManualAccountOverride));
            await SeedMastersAsync(db);

            var csv =
                "Date,VoucherType,From Account (Credit),To Account (Debit),Amount,UTR / Ref No,InstrumentType,Narration\n" +
                "10/04/2026,Contra,HDFC Bank,Unmapped Cash,12500,NEFT-100,NEFT,Branch cash\n" +
                "11/04/2026,Payment,Cash-in-Hand,Office Rent Expense,6000,,Cash,April rent\n";

            var parsed = await service.ParseAsync(1, Encoding.UTF8.GetBytes(csv), "commit.csv", "text/csv");
            Assert.Equal(1, parsed.ErrorRows);
            Assert.Null(parsed.Rows[0].DebitAccountId);

            // Simulate user inline dropdown override in preview
            parsed.Rows[0].DebitAccountId = 102;
            parsed.Rows[0].DebitAccountName = "Cash-in-Hand";
            parsed.Rows[0].ValidationError = null;

            var commitRes = await service.CommitAsync(1, "rahul", new VoucherBulkCommitRequestDto
            {
                AutoPost = true,
                SkipDuplicates = true,
                FileName = "commit.csv",
                FileHash = parsed.FileHash,
                Rows = parsed.Rows
            });

            Assert.Equal(2, commitRes.ImportedCount);
            Assert.Equal(2, commitRes.PostedCount);
            Assert.Equal(0, commitRes.SkippedCount);
            Assert.Empty(commitRes.Errors);
            Assert.NotNull(commitRes.ImportBatchId);

            var journals = await db.Journals
                .Include(j => j.Lines)
                .OrderBy(j => j.Id)
                .ToListAsync();
            Assert.Equal(2, journals.Count);

            // First voucher: Contra, Debit Cash-in-Hand (102) 12500, Credit HDFC Bank (101) 12500
            var j1 = journals[0];
            Assert.Equal("Contra", j1.VoucherType);
            Assert.Equal(JournalStatus.Posted, j1.Status);
            Assert.Equal("NEFT-100", j1.InstrumentNo);
            Assert.Equal("NEFT", j1.InstrumentType);
            Assert.Equal(2, j1.Lines!.Count);
            Assert.Equal(12500m, j1.Lines.Sum(l => l.Debit));
            Assert.Equal(12500m, j1.Lines.Sum(l => l.Credit));
            Assert.Contains(j1.Lines, l => l.AccountId == 102 && l.Debit == 12500m && l.Credit == 0m);
            Assert.Contains(j1.Lines, l => l.AccountId == 101 && l.Credit == 12500m && l.Debit == 0m);

            // ImportBatch & AuditLog logged
            var batch = await db.ImportBatches.FirstAsync(b => b.Id == commitRes.ImportBatchId);
            Assert.Equal("Voucher", batch.EntityType);
            Assert.Equal("commit.csv", batch.FileName);
            Assert.Equal(2, batch.ImportedCount);
            Assert.Equal(18500m, batch.TotalOpeningDebit);
            Assert.Equal(18500m, batch.TotalOpeningCredit);
            Assert.Equal("Committed", batch.Status);

            var audit = await db.AuditLogs.FirstOrDefaultAsync(a => a.Action == "ImportCommitted" && a.EntityType == "Voucher");
            Assert.NotNull(audit);

            // Also verify AutoPost = false creates Draft vouchers
            var draftCommit = await service.CommitAsync(1, "rahul", new VoucherBulkCommitRequestDto
            {
                AutoPost = false,
                FileName = "drafts.csv",
                Rows = new List<VoucherBulkImportRowDto>
                {
                    new()
                    {
                        RowNumber = 1,
                        VoucherDate = new DateTime(2026, 4, 20, 0, 0, 0, DateTimeKind.Utc),
                        VoucherType = "Journal",
                        FromAccountName = "HDFC Bank",
                        ToAccountName = "Office Rent Expense",
                        Amount = 1500m,
                        Narration = "Draft journal"
                    }
                }
            });

            Assert.Equal(1, draftCommit.ImportedCount);
            Assert.Equal(0, draftCommit.PostedCount);
            var draftJournal = await db.Journals.FirstAsync(j => j.Id == draftCommit.CreatedVoucherIds[0]);
            Assert.Equal(JournalStatus.Draft, draftJournal.Status);
            Assert.Equal("DRAFT", draftJournal.VoucherNo);
        }

        [Fact]
        public async Task ImportController_ParseAndCommitVouchersEndpoints_WorkEndToEnd()
        {
            var (db, voucherImportSvc) = CreateContextAndService(nameof(ImportController_ParseAndCommitVouchersEndpoints_WorkEndToEnd));
            await SeedMastersAsync(db);

            var controller = new ImportController(
                new Mock<IBulkImportService>().Object,
                new Mock<IPurchaseBulkImportService>().Object,
                voucherImportSvc,
                new Mock<IXmlMigrationService>().Object);

            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                    {
                        new Claim(ClaimTypes.NameIdentifier, "1"),
                        new Claim(ClaimTypes.Name, "admin"),
                        new Claim("CompanyId", "1")
                    }, "Test"))
                }
            };

            var csv = "Date,VoucherType,From Account (Credit),To Account (Debit),Amount,UTR / Ref No\n" +
                      "10/04/2026,Contra,HDFC Bank,Cash-in-Hand,7500,CTR-777\n";
            await using var ms = new MemoryStream(Encoding.UTF8.GetBytes(csv));
            IFormFile formFile = new FormFile(ms, 0, ms.Length, "file", "ctrl_vouchers.csv")
            {
                Headers = new HeaderDictionary(),
                ContentType = "text/csv"
            };

            var parseAction = await controller.ParseVouchers(formFile, financialYearId: 10, CancellationToken.None);
            var parseOk = Assert.IsType<OkObjectResult>(parseAction.Result);
            var parsed = Assert.IsType<VoucherBulkParseResponseDto>(parseOk.Value);
            Assert.Equal(1, parsed.ValidRows);
            Assert.Equal(7500m, parsed.TotalAmount);

            var commitAction = await controller.CommitVouchers(new VoucherBulkCommitRequestDto
            {
                AutoPost = true,
                SkipDuplicates = true,
                FileName = "ctrl_vouchers.csv",
                Rows = parsed.Rows
            }, CancellationToken.None);

            var commitOk = Assert.IsType<OkObjectResult>(commitAction.Result);
            var committed = Assert.IsType<VoucherBulkCommitResponseDto>(commitOk.Value);
            Assert.Equal(1, committed.ImportedCount);
            Assert.Equal(1, committed.PostedCount);
        }

        [Fact]
        public async Task ParseAndCommit_ContraRejectsExpenseAndPartyAccounts_AllowsCashAndBank()
        {
            var (db, service) = CreateContextAndService(nameof(ParseAndCommit_ContraRejectsExpenseAndPartyAccounts_AllowsCashAndBank));
            await SeedMastersAsync(db);

            var csv =
                "Date,VoucherType,From Account (Credit),To Account (Debit),Amount,Narration\n" +
                "10/04/2026,Contra,HDFC Bank,Office Rent Expense,1500,Invalid expense contra\n" +
                "11/04/2026,Contra,ABC Distributors,Cash-in-Hand,2500,Invalid customer contra\n" +
                "12/04/2026,Contra,HDFC Bank,Cash-in-Hand,5000,Valid bank to cash contra\n";

            var parsed = await service.ParseAsync(1, Encoding.UTF8.GetBytes(csv), "contra-rules.csv", "text/csv", financialYearId: 10);

            Assert.Equal(3, parsed.TotalRows);
            Assert.Equal(2, parsed.ErrorRows);
            Assert.Equal(1, parsed.ValidRows);
            Assert.Contains("Cash-in-hand or Bank Accounts", parsed.Rows[0].ValidationError, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Cash-in-hand or Bank Accounts", parsed.Rows[1].ValidationError, StringComparison.OrdinalIgnoreCase);
            Assert.Null(parsed.Rows[2].ValidationError);

            var commitRes = await service.CommitAsync(1, "accountant", new VoucherBulkCommitRequestDto
            {
                AutoPost = true,
                SkipDuplicates = true,
                FileName = "contra-rules.csv",
                Rows = parsed.Rows
            });

            Assert.Equal(1, commitRes.ImportedCount);
            Assert.Equal(2, commitRes.SkippedCount);
            Assert.Equal(2, commitRes.ErrorCount);
            Assert.All(commitRes.Errors, e => Assert.Contains("Cash-in-hand or Bank Accounts", e, StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public async Task ParseAndCommit_AllowsCrossTypeUtrPairs_AndIgnoresNarrationOnlyUtrMatches()
        {
            var (db, service) = CreateContextAndService(nameof(ParseAndCommit_AllowsCrossTypeUtrPairs_AndIgnoresNarrationOnlyUtrMatches));
            await SeedMastersAsync(db);

            // Existing Receipt with UTR "IMPS-VERIFY-1" and existing Payment whose Narration mentions "IMPS-CHRG-99"
            db.Journals.AddRange(
                new Journal
                {
                    Id = 601,
                    CompanyId = 1,
                    FinancialYearId = 10,
                    VoucherDate = new DateTime(2026, 4, 4, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Receipt",
                    VoucherNo = "RCP-601",
                    Narration = "Rs 1 verification credit",
                    InstrumentNo = "IMPS-VERIFY-1",
                    Status = JournalStatus.Posted
                },
                new Journal
                {
                    Id = 602,
                    CompanyId = 1,
                    FinancialYearId = 10,
                    VoucherDate = new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Payment",
                    VoucherNo = "PMT-602",
                    Narration = "IMPS bank charges for Ref IMPS-CHRG-99",
                    InstrumentNo = null,
                    Status = JournalStatus.Posted
                });
            await db.SaveChangesAsync();

            var csv =
                "Date,VoucherType,From Account (Credit),To Account (Debit),Amount,UTR / Ref No,Narration\n" +
                "10/04/2026,Payment,HDFC Bank,Office Rent Expense,1,IMPS-VERIFY-1,Rs 1 verification debit matching existing Receipt UTR\n" +
                "10/04/2026,Receipt,ABC Distributors,HDFC Bank,1,IMPS-PAIR-2,Rs 1 verification credit in batch\n" +
                "10/04/2026,Payment,HDFC Bank,XYZ Traders,1,IMPS-PAIR-2,Rs 1 verification debit in same batch\n" +
                "11/04/2026,Payment,HDFC Bank,Office Rent Expense,500,IMPS-CHRG-99,Actual IMPS payment matching another narration\n" +
                "12/04/2026,Receipt,ABC Distributors,HDFC Bank,2500,IMPS-VERIFY-1,Same-type duplicate Receipt\n";

            var parsed = await service.ParseAsync(1, Encoding.UTF8.GetBytes(csv), "cross-type-utr.csv", "text/csv", financialYearId: 10);

            Assert.Equal(5, parsed.TotalRows);
            Assert.Equal(4, parsed.ValidRows);
            Assert.Equal(1, parsed.DuplicateRows);
            Assert.False(parsed.Rows[0].IsDuplicate);
            Assert.False(parsed.Rows[1].IsDuplicate);
            Assert.False(parsed.Rows[2].IsDuplicate);
            Assert.False(parsed.Rows[3].IsDuplicate);
            Assert.True(parsed.Rows[4].IsDuplicate);

            // Commit with SkipDuplicates = false for the 4 non-duplicate cross-type rows
            var commitRes = await service.CommitAsync(1, "accountant", new VoucherBulkCommitRequestDto
            {
                AutoPost = true,
                SkipDuplicates = false,
                FileName = "cross-type-utr.csv",
                Rows = parsed.Rows.Take(4).ToList()
            });

            Assert.Equal(4, commitRes.ImportedCount);
            Assert.Equal(4, commitRes.PostedCount);
            Assert.Equal(0, commitRes.SkippedCount);
            Assert.Empty(commitRes.Errors);
        }
    }
}
