using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Reports.Taxation;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class V16G1Gstr2bReconProTests
    {
        private static ApplicationDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var db = new ApplicationDbContext(options, new MockCurrentUserService());
            db.Companies.Add(new Company
            {
                Id = 1,
                CompanyCode = "G1PRO",
                CompanyName = "G1 Recon Pro Co",
                StateCode = "24",
                IsActive = true,
                RegistrationType = RegistrationType.Regular
            });
            db.SaveChanges();
            return db;
        }

        [Fact]
        public async Task ReconcileGstr2bAsync_CdnrCreditNote_MatchesPurchaseReturnWithNegativeItc()
        {
            await using var db = CreateDbContext();
            var party = new Party
            {
                Id = 10,
                CompanyId = 1,
                PartyName = "Alpha Suppliers",
                GSTIN = "24AAACA1234A1Z5",
                StateCode = "24",
                AccountId = 100
            };
            db.Parties.Add(party);

            var invDate = new DateTime(2026, 7, 10, 0, 0, 0, DateTimeKind.Utc);
            db.Invoices.Add(new Invoice
            {
                Id = 101,
                CompanyId = 1,
                InvoiceNo = "PUR-001",
                InvoiceType = "Purchase",
                InvoiceDate = invDate,
                PartyId = 10,
                GrossAmount = 10000m,
                CGSTAmount = 900m,
                SGSTAmount = 900m,
                TaxAmount = 1800m,
                NetAmount = 11800m
            });
            db.Invoices.Add(new Invoice
            {
                Id = 102,
                CompanyId = 1,
                InvoiceNo = "PR-001",
                InvoiceType = "PurchaseReturn",
                InvoiceDate = invDate.AddDays(5),
                PartyId = 10,
                Remarks = "Supplier Inv: CN-2026-01",
                GrossAmount = 2000m,
                CGSTAmount = 180m,
                SGSTAmount = 180m,
                TaxAmount = 360m,
                NetAmount = 2360m
            });
            await db.SaveChangesAsync();

            var gstr2bJson = """
            {
              "data": {
                "docdata": {
                  "b2b": [
                    {
                      "ctin": "24AAACA1234A1Z5",
                      "trdnm": "Alpha Suppliers",
                      "inv": [
                        {
                          "inum": "PUR-001",
                          "dt": "10-07-2026",
                          "txval": 10000,
                          "cgst": 900,
                          "sgst": 900,
                          "igst": 0
                        }
                      ]
                    }
                  ],
                  "cdnr": [
                    {
                      "ctin": "24AAACA1234A1Z5",
                      "trdnm": "Alpha Suppliers",
                      "nt": [
                        {
                          "ntnum": "CN-2026-01",
                          "dt": "15-07-2026",
                          "ntty": "C",
                          "txval": 2000,
                          "cgst": 180,
                          "sgst": 180,
                          "igst": 0
                        }
                      ]
                    }
                  ]
                }
              }
            }
            """;

            var service = new GstReportService(db);
            var result = await service.ReconcileGstr2bAsync(1, 2026, 7, gstr2bJson);

            Assert.Equal(2, result.MatchedCount);
            Assert.Equal(0, result.AmountMismatchCount);
            Assert.Equal(0, result.MissingIn2BCount);
            Assert.Equal(0, result.MissingInBooksCount);
            Assert.Equal(8000m, result.TotalBooksTaxable);
            Assert.Equal(1440m, result.TotalBooksItc);
            Assert.Equal(8000m, result.TotalGstr2bTaxable);
            Assert.Equal(1440m, result.TotalGstr2bItc);

            var cdnrRow = Assert.Single(result.Rows, r => r.DocumentType == "CDNR");
            Assert.Equal("Matched", cdnrRow.Status);
            Assert.Equal(-2000m, cdnrRow.BooksTaxable);
            Assert.Equal(-360m, cdnrRow.BooksTotalTax);
            Assert.Equal(-2000m, cdnrRow.Gstr2bTaxable);
            Assert.Equal(-360m, cdnrRow.Gstr2bTotalTax);
        }

        [Fact]
        public async Task ReconcileGstr2bAsync_Pass2FuzzyMatch_MatchesByGstinAndAmountWhenInvoicePrefixDiffers()
        {
            await using var db = CreateDbContext();
            db.Parties.Add(new Party
            {
                Id = 20,
                CompanyId = 1,
                PartyName = "Beta Distributors",
                GSTIN = "24AAACB5678B1Z2",
                StateCode = "24",
                AccountId = 200
            });

            db.Invoices.Add(new Invoice
            {
                Id = 201,
                CompanyId = 1,
                InvoiceNo = "PUR-88",
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 7, 10, 0, 0, 0, DateTimeKind.Utc),
                PartyId = 20,
                GrossAmount = 5000m,
                CGSTAmount = 450m,
                SGSTAmount = 450m,
                TaxAmount = 900m,
                NetAmount = 5900m
            });
            await db.SaveChangesAsync();

            // Completely different invoice number format, same GSTIN, amount within Rs 1, date within 15 days
            var gstr2bJson = """
            {
              "b2b": [
                {
                  "ctin": "24AAACB5678B1Z2",
                  "trdnm": "Beta Distributors",
                  "inv": [
                    {
                      "inum": "BD/26-27/INV-9942",
                      "dt": "14-07-2026",
                      "txval": 5000.50,
                      "cgst": 450.00,
                      "sgst": 450.00,
                      "igst": 0
                    }
                  ]
                }
              ]
            }
            """;

            var service = new GstReportService(db);
            var result = await service.ReconcileGstr2bAsync(1, 2026, 7, gstr2bJson);

            Assert.Equal(1, result.MatchedCount);
            Assert.Equal(0, result.MissingIn2BCount);
            Assert.Equal(0, result.MissingInBooksCount);

            var row = Assert.Single(result.Rows);
            Assert.Equal("Matched", row.Status);
            Assert.Equal("Matched by GSTIN + Amount (Inv No differs)", row.MatchNote);
            Assert.Equal("PUR-88", row.InvoiceNo);
            Assert.Equal("BD/26-27/INV-9942", row.Gstr2bInvoiceNo);
        }

        [Fact]
        public async Task ExportGstr2bReconciliationExcelAsync_ProducesValidWorkbookWithThreeWorksheets()
        {
            await using var db = CreateDbContext();
            db.Parties.Add(new Party
            {
                Id = 30,
                CompanyId = 1,
                PartyName = "Gamma Traders",
                GSTIN = "24AAACG9999C1Z1",
                StateCode = "24",
                AccountId = 300
            });
            db.Invoices.Add(new Invoice
            {
                Id = 301,
                CompanyId = 1,
                InvoiceNo = "PUR-301",
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 7, 5, 0, 0, 0, DateTimeKind.Utc),
                PartyId = 30,
                GrossAmount = 1000m,
                CGSTAmount = 90m,
                SGSTAmount = 90m,
                TaxAmount = 180m,
                NetAmount = 1180m
            });
            db.Invoices.Add(new Invoice
            {
                Id = 302,
                CompanyId = 1,
                InvoiceNo = "PUR-302",
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 7, 8, 0, 0, 0, DateTimeKind.Utc),
                PartyId = 30,
                GrossAmount = 2000m,
                CGSTAmount = 180m,
                SGSTAmount = 180m,
                TaxAmount = 360m,
                NetAmount = 2360m
            });
            await db.SaveChangesAsync();

            var gstr2bJson = """
            {
              "b2b": [
                {
                  "ctin": "24AAACG9999C1Z1",
                  "trdnm": "Gamma Traders",
                  "inv": [
                    {
                      "inum": "PUR-301",
                      "dt": "05-07-2026",
                      "txval": 1000,
                      "cgst": 90,
                      "sgst": 90,
                      "igst": 0
                    }
                  ]
                }
              ]
            }
            """;

            var service = new GstReportService(db);
            var export = await service.ExportGstr2bReconciliationExcelAsync(1, 2026, 7, gstr2bJson);

            Assert.Equal("GSTR2B_Recon_2026_07.xlsx", export.FileName);
            Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", export.ContentType);
            Assert.NotEmpty(export.Content);

            using var ms = new MemoryStream(export.Content);
            using var wb = new XLWorkbook(ms);
            Assert.Equal(3, wb.Worksheets.Count);
            Assert.NotNull(wb.Worksheets.FirstOrDefault(w => w.Name == "Summary"));
            Assert.NotNull(wb.Worksheets.FirstOrDefault(w => w.Name == "All Rows"));
            Assert.NotNull(wb.Worksheets.FirstOrDefault(w => w.Name == "Action Required"));

            var wsAll = wb.Worksheet("All Rows");
            Assert.Equal("Status", wsAll.Cell(1, 1).GetString());
            Assert.Equal("Doc Type", wsAll.Cell(1, 2).GetString());
            Assert.Equal("Match Note", wsAll.Cell(1, 14).GetString());

            // All Rows has 2 data rows (1 Matched + 1 MissingIn2B); Action Required has only the 1 MissingIn2B row
            Assert.Equal(3, wsAll.LastRowUsed()!.RowNumber());
            var wsAction = wb.Worksheet("Action Required");
            Assert.Equal(2, wsAction.LastRowUsed()!.RowNumber());
            Assert.Equal("MissingIn2B", wsAction.Cell(2, 1).GetString());
        }
    }
}
