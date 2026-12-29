using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.GST.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Audit;
using CheckBook.Infrastructure.GST;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Reports.Taxation;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class Phase9StatutoryP0Tests : PostgreSQLIntegrationTestBase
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

        private static async Task<(Company company, FinancialYear fy, Warehouse wh, Dictionary<string, Account> accounts)> SeedCompanyAsync(
            ApplicationDbContext db,
            int companyId)
        {
            var company = new Company
            {
                Id = companyId,
                CompanyName = $"Phase9 Co {companyId}",
                CompanyCode = $"P9{companyId}",
                Address = "101 MG Road",
                City = "Ahmedabad",
                GSTNo = "24AAAAA0000A1Z5",
                StateCode = "24",
                PinCode = "380001",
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
                WarehouseName = "Main Warehouse",
                IsActive = true
            };
            db.Warehouses.Add(wh);

            var seeded = new[]
            {
                new Account { CompanyId = companyId, AccountCode = "EQT001", AccountName = "Capital Account", AccountGroup = "Capital Account", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST001", AccountName = "Cash", AccountGroup = "Cash-in-hand", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST002", AccountName = "Bank Account", AccountGroup = "Bank Accounts", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST003", AccountName = "Inventory", AccountGroup = "Current Assets", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST005", AccountName = "Fixed Assets", AccountGroup = "Fixed Assets", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST007", AccountName = "Input CGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST008", AccountName = "Input SGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST009", AccountName = "Input IGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA005", AccountName = "Output CGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA006", AccountName = "Output SGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA007", AccountName = "Output IGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC001", AccountName = "Sales", AccountGroup = "Direct Incomes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC002", AccountName = "Sales Return", AccountGroup = "Direct Incomes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP001", AccountName = "Purchase", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP002", AccountName = "Purchase Return", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP006", AccountName = "COGS", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC003", AccountName = "Round Off", AccountGroup = "Indirect Expenses", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
            };
            db.Accounts.AddRange(seeded);
            await db.SaveChangesAsync();

            return (company, fy, wh, seeded.ToDictionary(a => a.AccountCode, a => a));
        }

        [Fact]
        public async Task GstRcmPurchase_CessSales_And_ExportLutSales_PostBalancedJournals()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _, _) = await SeedCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var supplier = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Unregistered GTA Transport",
                PartyType = "Supplier",
                RegistrationType = RegistrationType.Regular,
                GSTIN = "24AABCS1429B1ZS",
                StateCode = "24"
            }, "tester");
            var domesticBuyer = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Ahmedabad Beverage House",
                PartyType = "Customer",
                RegistrationType = RegistrationType.Regular,
                GSTIN = "24AABCU9603R1ZM",
                StateCode = "24"
            }, "tester");
            var exportBuyer = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Dubai Overseas Foods LLC",
                PartyType = "Customer",
                RegistrationType = RegistrationType.Unregistered,
                StateCode = "97"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "SODA-1",
                ProductName = "Aerated Soda Pack",
                HSNCode = "2202",
                Unit = "BOX",
                PurchasePrice = 500m,
                SalePrice = 1000m,
                GSTPercent = 18m,
                CessPercent = 12m,
                IsStockItem = true,
                OpeningStock = 50m
            }, companyId);

            var invSvc = new InvoiceService(db, new SequenceService(db), new PeriodLockService(db), new AuditService(db));

            // 1. Purchase under Reverse Charge (RCM)
            // Qty 10 * 500 = 5,000 taxable; 18% GST = 900 -> Supplier payable MUST be 5,000 (GST self-assessed via RCM!)
            int rcmPurchaseId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                PartyId = supplier.Id,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 6, 10, 0, 0, 0, DateTimeKind.Utc),
                IsReverseCharge = true,
                Items =
                [
                    new InvoiceItemCreateDto
                    {
                        ProductId = prodId,
                        Quantity = 10m,
                        Rate = 500m,
                        GSTPercent = 18m,
                        CessPercent = 0m
                    }
                ]
            }, companyId, "tester");

            var rcmInv = await db.Invoices
                .Include(i => i.Journal!).ThenInclude(j => j.Lines!)
                .ThenInclude(l => l.Account)
                .FirstAsync(i => i.Id == rcmPurchaseId);

            Assert.True(rcmInv.IsReverseCharge);
            Assert.Equal(900m, rcmInv.TaxAmount);
            Assert.Equal(5000m, rcmInv.NetAmount); // Supplier payable = Taxable only

            var rcmLines = rcmInv.Journal!.Lines!;
            Assert.Equal(rcmLines.Sum(l => l.Debit), rcmLines.Sum(l => l.Credit));
            Assert.Contains(rcmLines, l => l.Account!.AccountName == "Input GST (RCM)" && l.Debit == 900m);
            Assert.Contains(rcmLines, l => l.Account!.AccountName == "Output GST RCM Payable" && l.Credit == 900m);
            Assert.Contains(rcmLines, l => l.AccountId == supplier.AccountId && l.Credit == 5000m);

            // 2. Sales Invoice with GST + Cess (18% GST + 12% Cess)
            // Qty 5 * 1000 = 5,000 taxable; 18% GST = 900 (450+450); 12% Cess = 600 => Net = 6,500
            int cessSalesId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                PartyId = domesticBuyer.Id,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 6, 12, 0, 0, 0, DateTimeKind.Utc),
                Items =
                [
                    new InvoiceItemCreateDto
                    {
                        ProductId = prodId,
                        Quantity = 5m,
                        Rate = 1000m,
                        GSTPercent = 18m,
                        CessPercent = 12m
                    }
                ]
            }, companyId, "tester");

            var cessInv = await db.Invoices
                .Include(i => i.Journal!).ThenInclude(j => j.Lines!)
                .ThenInclude(l => l.Account)
                .FirstAsync(i => i.Id == cessSalesId);

            Assert.Equal(600m, cessInv.CessAmount);
            Assert.Equal(1500m, cessInv.TaxAmount);
            Assert.Equal(6500m, cessInv.NetAmount);
            Assert.Equal(cessInv.Journal!.Lines!.Sum(l => l.Debit), cessInv.Journal.Lines!.Sum(l => l.Credit));
            Assert.Contains(cessInv.Journal.Lines!, l => l.Account!.AccountName == "Output GST Cess" && l.Credit == 600m);

            // 3. Export under LUT Sales Invoice (GST & Cess MUST be forced to 0)
            int exportId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                PartyId = exportBuyer.Id,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                IsExportLut = true,
                LutNumber = "AD240426000999X",
                Items =
                [
                    new InvoiceItemCreateDto
                    {
                        ProductId = prodId,
                        Quantity = 4m,
                        Rate = 1000m,
                        GSTPercent = 18m,
                        CessPercent = 12m
                    }
                ]
            }, companyId, "tester");

            var exportInv = await db.Invoices.FirstAsync(i => i.Id == exportId);
            Assert.True(exportInv.IsExportLut);
            Assert.Equal("AD240426000999X", exportInv.LutNumber);
            Assert.Equal(0m, exportInv.TaxAmount);
            Assert.Equal(0m, exportInv.CessAmount);
            Assert.Equal(4000m, exportInv.NetAmount);
        }

        [Fact]
        public async Task EInvoiceIrn_GenerationCancellation_And_GstImsActions_PersistAndAudit()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _, _) = await SeedCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var b2bBuyer = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "B2B Distributor",
                PartyType = "Customer",
                RegistrationType = RegistrationType.Regular,
                GSTIN = "24AABCU9603R1ZM",
                StateCode = "24",
                Pincode = "380009"
            }, "tester");
            var b2bSupplier = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "B2B Manufacturer",
                PartyType = "Supplier",
                RegistrationType = RegistrationType.Regular,
                GSTIN = "24AABCS1429B1ZS",
                StateCode = "24",
                Pincode = "380015"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "OIL-5L",
                ProductName = "Refined Oil 5L",
                HSNCode = "1512",
                Unit = "CAN",
                PurchasePrice = 400m,
                SalePrice = 600m,
                GSTPercent = 5m,
                IsStockItem = true,
                OpeningStock = 25m
            }, companyId);

            var invSvc = new InvoiceService(db, new SequenceService(db), new PeriodLockService(db), new AuditService(db));
            int salesId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                PartyId = b2bBuyer.Id,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc),
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 5m, Rate = 600m, GSTPercent = 5m }]
            }, companyId, "tester");

            int purchId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                PartyId = b2bSupplier.Id,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 7, 2, 0, 0, 0, DateTimeKind.Utc),
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 5m, Rate = 400m, GSTPercent = 5m }]
            }, companyId, "tester");

            var eInvSvc = new EInvoiceService(db, new SandboxEInvoiceProvider());

            // 1. Generate e-Invoice IRN + AckNo + Signed QR
            var gen = await eInvSvc.GenerateEInvoiceAsync(companyId, salesId, "accountant1");
            Assert.Equal(64, gen.Irn.Length);
            Assert.False(string.IsNullOrWhiteSpace(gen.AckNo));
            Assert.Contains(".", gen.SignedQrCode);
            Assert.Equal("Generated", gen.EInvoiceStatus);
            Assert.Contains("\"Version\": \"1.1\"", gen.PayloadJson!);

            // 2. Cancel e-Invoice
            var cancelled = await eInvSvc.CancelEInvoiceAsync(companyId, salesId, "Wrong GSTIN", "accountant1");
            Assert.Equal("Cancelled", cancelled.EInvoiceStatus);

            // 3. GST IMS Accept / Reject
            var imsAcc = await eInvSvc.SetImsActionAsync(companyId, purchId, new ImsActionRequestDto { Action = "Accepted", Remarks = "Verified" }, "accountant1");
            Assert.Equal("Accepted", imsAcc.ImsAction);
            var imsRej = await eInvSvc.SetImsActionAsync(companyId, purchId, new ImsActionRequestDto { Action = "Rejected", Remarks = "Wrong rate" }, "accountant1");
            Assert.Equal("Rejected", imsRej.ImsAction);
        }

        [Fact]
        public async Task McaEditLogDiff_And_ScheduleIIIBalanceSheet_AreAccurateAndBalanced()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId, username: "auditor_user");
            using var db = GetDbContext(ctx);
            var (_, fy, _, accounts) = await SeedCompanyAsync(db, companyId);

            // Update Product so automatic MCA AuditLog captures OldValues -> NewValues diff
            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "SKU-9",
                ProductName = "Sugar 50Kg",
                Unit = "BAG",
                PurchasePrice = 1800m,
                SalePrice = 2000m,
                GSTPercent = 5m
            }, companyId);

            await prodSvc.UpdateProductAsync(prodId, new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "SKU-9",
                ProductName = "Sugar 50Kg",
                Unit = "BAG",
                PurchasePrice = 1850m,
                SalePrice = 2150m,
                GSTPercent = 5m
            }, companyId);

            var auditSvc = new AuditService(db);
            var editLogs = await auditSvc.GetEditLogsAsync(companyId, entityType: "Product");
            var updateLog = editLogs.FirstOrDefault(l => l.Action.Contains("Update") && l.EntityId == prodId);
            Assert.NotNull(updateLog);
            Assert.Contains(updateLog!.FieldDiffs, d => d.FieldName == "SalePrice" && d.OldValue == "2000.00" || (d.FieldName == "SalePrice" && d.OldValue != d.NewValue));
            Assert.Contains(updateLog.FieldDiffs, d => d.FieldName == "PurchasePrice");

            var excelBytes = await auditSvc.ExportEditLogExcelAsync(companyId, entityType: "Product");
            Assert.True(excelBytes.Length > 1000);

            // Post a capital introduction + bank entry and check Schedule III Balance Sheet
            db.Journals.Add(new Journal
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                VoucherDate = new DateTime(2026, 4, 15, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Receipt",
                VoucherNo = "REC-S3-1",
                Narration = "Share Capital introduced",
                Status = JournalStatus.Posted,
                Lines =
                [
                    new JournalLine { CompanyId = companyId, AccountId = accounts["AST002"].Id, Debit = 100000m, Credit = 0m },
                    new JournalLine { CompanyId = companyId, AccountId = accounts["EQT001"].Id, Debit = 0m, Credit = 100000m }
                ]
            });
            await db.SaveChangesAsync();

            var tb = new TrialBalanceService(db);
            var pnl = new ProfitAndLossService(tb);
            var bsSvc = new BalanceSheetService(tb, pnl, db);

            var scheduleIII = await bsSvc.GetScheduleIIIBalanceSheetAsync(companyId);
            Assert.Equal(100000m, scheduleIII.TotalEquityAndLiabilities);
            Assert.Equal(100000m, scheduleIII.TotalAssets);
            Assert.Contains(scheduleIII.EquityAndLiabilities, s => s.Heading.Contains("Shareholders' Funds"));
            Assert.Contains(scheduleIII.Assets, s => s.Heading.Contains("Current Assets"));
        }

        [Fact]
        public async Task XmlMigration_RejectsXxe_ParsesAndCommitsIdempotently()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId, username: "migrator");
            using var db = GetDbContext(ctx);
            await SeedCompanyAsync(db, companyId);

            var xmlSvc = new XmlMigrationService(db);

            // 1. XXE Payload MUST be rejected
            const string xxeXml = """
                <?xml version="1.0"?>
                <!DOCTYPE foo [ <!ENTITY xxe SYSTEM "file:///c:/windows/win.ini"> ]>
                <ENVELOPE><BODY><IMPORTDATA><REQUESTDATA><MESSAGE>
                <LEDGER NAME="&xxe;"><PARENT>Sundry Debtors</PARENT></LEDGER>
                </MESSAGE></REQUESTDATA></IMPORTDATA></BODY></ENVELOPE>
                """;
            await Assert.ThrowsAsync<System.Xml.XmlException>(() =>
                xmlSvc.ParseXmlAsync(companyId, new XmlMigrationRequestDto { FileName = "xxe.xml", XmlContent = xxeXml }));

            // 2. Valid accounting Master.xml parse + commit
            const string validXml = """
                <ENVELOPE>
                  <BODY>
                    <IMPORTDATA>
                      <REQUESTDATA>
                        <MESSAGE>
                          <GROUP NAME="Regional Distributors">
                            <PARENT>Sundry Debtors</PARENT>
                          </GROUP>
                          <LEDGER NAME="Shree Ganesh Traders">
                            <PARENT>Regional Distributors</PARENT>
                            <PARTYGSTIN>27AABCU9603R1ZM</PARTYGSTIN>
                            <INCOMETAXNUMBER>AABCU9603R</INCOMETAXNUMBER>
                            <LEDSTATENAME>Maharashtra</LEDSTATENAME>
                            <ADDRESS.LIST><ADDRESS>14 APMC Market</ADDRESS></ADDRESS.LIST>
                            <OPENINGBALANCE>-25000.00</OPENINGBALANCE>
                          </LEDGER>
                          <LEDGER NAME="Kisan Oil Mill Supplier">
                            <PARENT>Sundry Creditors</PARENT>
                            <PARTYGSTIN>24AABCK1111A1Z5</PARTYGSTIN>
                            <OPENINGBALANCE>12000.00</OPENINGBALANCE>
                          </LEDGER>
                          <LEDGER NAME="Office Tea Expense">
                            <PARENT>Indirect Expenses</PARENT>
                            <OPENINGBALANCE>-1500.00</OPENINGBALANCE>
                          </LEDGER>
                          <STOCKITEM NAME="Fortune Refined Oil 1L">
                            <PARENT>Edible Oils</PARENT>
                            <BASEUNITS>PCS</BASEUNITS>
                            <HSNCODE>15121910</HSNCODE>
                            <GSTRATE>5</GSTRATE>
                            <OPENINGBALANCE>120 PCS</OPENINGBALANCE>
                            <OPENINGRATE>135.00/PCS</OPENINGRATE>
                          </STOCKITEM>
                        </MESSAGE>
                      </REQUESTDATA>
                    </IMPORTDATA>
                  </BODY>
                </ENVELOPE>
                """;

            var preview = await xmlSvc.ParseXmlAsync(companyId, new XmlMigrationRequestDto
            {
                FileName = "Master.xml",
                XmlContent = validXml
            });
            Assert.Equal(1, preview.GroupCount);
            Assert.Equal(2, preview.PartyCount);
            Assert.Equal(1, preview.AccountCount);
            Assert.Equal(1, preview.ProductCount);

            var firstCommit = await xmlSvc.CommitXmlAsync(companyId, "migrator", new XmlMigrationRequestDto
            {
                FileName = "Master.xml",
                XmlContent = validXml
            });
            Assert.Equal(1, firstCommit.ImportedGroups);
            Assert.Equal(2, firstCommit.ImportedParties);
            Assert.Equal(1, firstCommit.ImportedAccounts);
            Assert.Equal(1, firstCommit.ImportedProducts);
            Assert.Equal(0, firstCommit.SkippedDuplicates);

            // Second commit MUST be idempotent (0 new, all skipped)
            var secondCommit = await xmlSvc.CommitXmlAsync(companyId, "migrator", new XmlMigrationRequestDto
            {
                FileName = "Master.xml",
                XmlContent = validXml
            });
            Assert.Equal(0, secondCommit.ImportedGroups);
            Assert.Equal(0, secondCommit.ImportedParties);
            Assert.Equal(0, secondCommit.ImportedAccounts);
            Assert.Equal(0, secondCommit.ImportedProducts);
            Assert.Equal(5, secondCommit.SkippedDuplicates);
        }
    }
}
