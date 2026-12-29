using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.API.Controllers.Administration;
using CheckBook.Application.AI;
using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Tests.Integration.Accounting;
using CheckBook.Tests.Unit.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class Batch4PrintAndImportTests : PostgreSQLIntegrationTestBase
    {
        private sealed class StubAiProvider : IAiModelProvider
        {
            public string ProviderName => "Stub";
            public Task<string?> GenerateJsonAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
                => Task.FromResult<string?>(null);
            public Task<string?> GenerateTextAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
                => Task.FromResult<string?>(null);
            public Task<string?> GenerateMultimodalJsonAsync(string systemPrompt, string userPrompt, byte[] mediaBytes, string mimeType, CancellationToken ct = default)
                => Task.FromResult<string?>(null);
        }

        private static async Task EnsureCompanySeedAsync(ApplicationDbContext db, int companyId, string codePrefix)
        {
            if (!await db.Companies.AnyAsync(c => c.Id == companyId))
            {
                db.Companies.Add(new Company
                {
                    Id = companyId,
                    CompanyName = $"Batch4 Co {companyId}",
                    CompanyCode = $"{codePrefix}{companyId}",
                    StateCode = "24",
                    IsActive = true
                });
                await db.SaveChangesAsync();
            }

            if (!await db.FinancialYears.AnyAsync(f => f.CompanyId == companyId && !f.IsClosed))
            {
                db.FinancialYears.Add(new FinancialYear
                {
                    CompanyId = companyId,
                    YearName = "2026-27",
                    StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                    IsCurrent = true,
                    IsClosed = false
                });
                await db.SaveChangesAsync();
            }

            if (!await db.Warehouses.AnyAsync(w => w.CompanyId == companyId && w.IsActive))
            {
                db.Warehouses.Add(new Warehouse
                {
                    CompanyId = companyId,
                    WarehouseCode = "MAIN",
                    WarehouseName = "Main Warehouse",
                    IsActive = true
                });
                await db.SaveChangesAsync();
            }

            if (!await db.Accounts.AnyAsync(a => a.CompanyId == companyId && a.IsSystem))
            {
                await new AccountSeedService(db).SeedDefaultAccountsAsync(companyId);
            }
        }

        [Fact]
        public void PrintTemplateController_Enforces_Admin_RBAC_On_Write_Endpoints()
        {
            var ctrlType = typeof(PrintTemplateController);
            var classAuth = ctrlType.GetCustomAttributes<AuthorizeAttribute>(inherit: true).ToList();
            Assert.Contains(classAuth, a => a.Policy == "RequireViewer");

            var updateMethod = ctrlType.GetMethod(nameof(PrintTemplateController.Update))!;
            var updateAuth = updateMethod.GetCustomAttributes<AuthorizeAttribute>(inherit: true).ToList();
            Assert.Contains(updateAuth, a => a.Policy == "RequireAdmin");

            var resetMethod = ctrlType.GetMethod(nameof(PrintTemplateController.Reset))!;
            var resetAuth = resetMethod.GetCustomAttributes<AuthorizeAttribute>(inherit: true).ToList();
            Assert.Contains(resetAuth, a => a.Policy == "RequireAdmin");
        }

        [Fact]
        public async Task PrintTemplateService_Persists_Validates_Isolates_And_Audits()
        {
            const int companyA = 9601;
            const int companyB = 9602;

            using var dbA = GetDbContext(CreateExecutionContext(companyA));
            using var dbB = GetDbContext(CreateExecutionContext(companyB));
            await EnsureCompanySeedAsync(dbA, companyA, "B4A");
            await EnsureCompanySeedAsync(dbB, companyB, "B4B");

            var svcA = new PrintTemplateService(dbA);
            var svcB = new PrintTemplateService(dbB);

            // Reset Company A baseline first
            var def = await svcA.ResetTemplateAsync(companyA, "adminA");
            Assert.Equal("A5", def.DefaultPaperSize);
            Assert.Equal("#1E3A8A", def.AccentColorHex);

            // Valid 1x1 PNG header bytes
            byte[] validPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
            var pngBase64 = Convert.ToBase64String(validPng);

            var updated = await svcA.UpdateTemplateAsync(companyA, new BillPrintTemplateDto
            {
                DefaultPaperSize = "A4",
                ShowLogo = true,
                LogoBase64 = pngBase64,
                UseCustomTitle = true,
                CustomTaxInvoiceTitle = "TAX INVOICE - ORIGINAL",
                AccentColorHex = "#0F766E",
                ShowMrp = true,
                ShowBankDetails = true,
                BankName = "HDFC Bank",
                BankAccountNo = "1234567890",
                BankIfsc = "HDFC0000123",
                FooterNote = "Thank you for your business!"
            }, "adminA");

            Assert.Equal("A4", updated.DefaultPaperSize);
            Assert.Equal("#0F766E", updated.AccentColorHex);
            Assert.True(updated.ShowLogo);

            // Tenant isolation: Company B remains default
            var loadedB = await svcB.GetTemplateAsync(companyB);
            Assert.Equal("A5", loadedB.DefaultPaperSize);
            Assert.False(loadedB.ShowLogo);

            // Audit log recorded WITHOUT raw logo base64
            var audit = await dbA.AuditLogs
                .Where(a => a.CompanyId == companyA && a.Action == "PrintTemplateUpdated")
                .OrderByDescending(a => a.Id)
                .FirstOrDefaultAsync();
            Assert.NotNull(audit);
            Assert.DoesNotContain(pngBase64, audit!.NewValues ?? string.Empty);

            // Validation failures: >256 KB logo, invalid magic bytes, invalid hex, invalid paper size
            var oversizedLogo = Convert.ToBase64String(new byte[(256 * 1024) + 64]);
            await Assert.ThrowsAsync<ValidationException>(() => svcA.UpdateTemplateAsync(companyA, new BillPrintTemplateDto
            {
                LogoBase64 = oversizedLogo
            }, "adminA"));

            var fakeTextLogo = Convert.ToBase64String("<svg></svg>"u8.ToArray());
            await Assert.ThrowsAsync<ValidationException>(() => svcA.UpdateTemplateAsync(companyA, new BillPrintTemplateDto
            {
                LogoBase64 = fakeTextLogo
            }, "adminA"));

            await Assert.ThrowsAsync<ValidationException>(() => svcA.UpdateTemplateAsync(companyA, new BillPrintTemplateDto
            {
                AccentColorHex = "red"
            }, "adminA"));

            await Assert.ThrowsAsync<ValidationException>(() => svcA.UpdateTemplateAsync(companyA, new BillPrintTemplateDto
            {
                DefaultPaperSize = "Letter"
            }, "adminA"));

            // Reset restores defaults and records audit
            var reset = await svcA.ResetTemplateAsync(companyA, "adminA");
            Assert.Equal("A5", reset.DefaultPaperSize);
            Assert.False(reset.ShowLogo);
            Assert.True(await dbA.AuditLogs.AnyAsync(a => a.CompanyId == companyA && a.Action == "PrintTemplateReset"));
        }

        [Fact]
        public async Task BulkImport_AtomicRollback_And_ServerRevalidation_Works()
        {
            const int companyId = 9603;
            using var db = GetDbContext(CreateExecutionContext(companyId));
            await EnsureCompanySeedAsync(db, companyId, "B4I");

            var svc = new BulkImportService(db, new ProductService(db), new PartyService(db), new StubAiProvider());

            var uniqueBadParty = $"BadParty-{Guid.NewGuid().ToString("N")[..5]}";
            var uniqueGoodParty = $"GoodParty-{Guid.NewGuid().ToString("N")[..5]}";

            // AtomicAllOrNothing = true MUST roll back even the valid first row when row 2 has bad GSTIN
            await Assert.ThrowsAsync<ValidationException>(() => svc.CommitAsync(companyId, "importer", new BulkImportCommitRequestDto
            {
                EntityType = "Customer",
                AtomicAllOrNothing = true,
                Rows =
                {
                    new BulkImportRowDto { RowNumber = 1, PartyName = uniqueGoodParty, Gstin = "24ABCDE1234F1Z5" },
                    new BulkImportRowDto { RowNumber = 2, PartyName = uniqueBadParty, Gstin = "INVALID-GSTIN" }
                }
            }));

            Assert.False(await db.Parties.AnyAsync(p => p.CompanyId == companyId && p.PartyName == uniqueGoodParty));
            Assert.False(await db.Parties.AnyAsync(p => p.CompanyId == companyId && p.PartyName == uniqueBadParty));

            // Edited valid rows commit and record ImportCommitted AuditLog
            var res = await svc.CommitAsync(companyId, "importer", new BulkImportCommitRequestDto
            {
                EntityType = "Customer",
                AtomicAllOrNothing = true,
                Rows =
                {
                    new BulkImportRowDto { RowNumber = 1, PartyName = uniqueGoodParty, City = "Rajkot", Gstin = "24ABCDE1234F1Z5" }
                }
            });

            Assert.Equal(1, res.ImportedCount);
            Assert.True(await db.Parties.AnyAsync(p => p.CompanyId == companyId && p.PartyName == uniqueGoodParty));
            Assert.True(await db.AuditLogs.AnyAsync(a => a.CompanyId == companyId && a.Action == "ImportCommitted"));
        }

        [Fact]
        public async Task PurchaseBulkImport_AtomicRollback_TenantGuard_And_AuditLog()
        {
            const int companyId = 9604;
            const int otherCompanyId = 9605;
            using var db = GetDbContext(CreateExecutionContext(companyId));
            using var dbOther = GetDbContext(CreateExecutionContext(otherCompanyId));
            await EnsureCompanySeedAsync(db, companyId, "B4P");
            await EnsureCompanySeedAsync(dbOther, otherCompanyId, "B4O");

            var foreignParty = await new PartyService(dbOther).CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = otherCompanyId,
                PartyName = $"ForeignSup-{Guid.NewGuid().ToString("N")[..5]}",
                PartyType = "Supplier",
                StateCode = "24"
            }, "tester");

            var partySvc = new PartyService(db);
            var prodSvc = new ProductService(db);
            var invoiceSvc = new InvoiceService(db, new DummySequenceService(), new DummyPeriodLockService(), new MockAuditService());
            var svc = new PurchaseBulkImportService(db, partySvc, prodSvc, invoiceSvc);

            var bill1 = $"B4-OK-{Guid.NewGuid().ToString("N")[..5]}";
            var bill2 = $"B4-BAD-{Guid.NewGuid().ToString("N")[..5]}";
            var rollbackSupplier = $"RollbackSup-{Guid.NewGuid().ToString("N")[..5]}";

            // AtomicAllOrNothing = true rolls back Bill 1 + auto-created supplier when Bill 2 fails GST% > 28
            await Assert.ThrowsAsync<ValidationException>(() => svc.CommitAsync(companyId, "importer", new PurchaseBillBulkCommitRequestDto
            {
                AutoCreateMissingMasters = true,
                AtomicAllOrNothing = true,
                Bills =
                {
                    new PurchaseBillImportDto
                    {
                        BillNo = bill1,
                        BillDate = new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc),
                        SupplierName = rollbackSupplier,
                        Items =
                        {
                            new PurchaseBillImportItemDto { ProductName = $"Prod-{bill1}", Quantity = 2, Rate = 100, GstPercent = 5 }
                        }
                    },
                    new PurchaseBillImportDto
                    {
                        BillNo = bill2,
                        BillDate = new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc),
                        SupplierName = rollbackSupplier,
                        Items =
                        {
                            new PurchaseBillImportItemDto { ProductName = $"Prod-{bill2}", Quantity = 1, Rate = 100, GstPercent = 50 }
                        }
                    }
                }
            }, CancellationToken.None, "Purchase"));

            Assert.False(await db.Invoices.AnyAsync(i => i.CompanyId == companyId && i.InvoiceNo == bill1));
            Assert.False(await db.Parties.AnyAsync(p => p.CompanyId == companyId && p.PartyName == rollbackSupplier));

            // Tenant isolation guard: spoofed MatchedSupplierId from company 9605 must NOT attach to invoice in company 9604
            var isolatedBillNo = $"B4-ISO-{Guid.NewGuid().ToString("N")[..5]}";
            var localSupName = $"LocalSup-{Guid.NewGuid().ToString("N")[..5]}";
            var okRes = await svc.CommitAsync(companyId, "importer", new PurchaseBillBulkCommitRequestDto
            {
                AutoCreateMissingMasters = true,
                AtomicAllOrNothing = true,
                Bills =
                {
                    new PurchaseBillImportDto
                    {
                        BillNo = isolatedBillNo,
                        BillDate = new DateTime(2026, 11, 22, 0, 0, 0, DateTimeKind.Utc),
                        SupplierName = localSupName,
                        MatchedSupplierId = foreignParty.Id, // cross-tenant spoof attempt
                        Items =
                        {
                            new PurchaseBillImportItemDto { ProductName = $"IsoProd-{isolatedBillNo}", Quantity = 3, Rate = 200, GstPercent = 12 }
                        }
                    }
                }
            }, CancellationToken.None, "Purchase");

            Assert.Equal(1, okRes.ImportedCount);
            var savedInv = await db.Invoices.FirstOrDefaultAsync(i => i.CompanyId == companyId && i.DocumentNo == isolatedBillNo);
            Assert.NotNull(savedInv);
            Assert.NotEqual(foreignParty.Id, savedInv!.PartyId);
            Assert.True(await db.AuditLogs.AnyAsync(a => a.CompanyId == companyId && a.Action == "ImportCommitted"));
        }

        [Fact]
        public async Task XmlMigration_Commits_EditedPreview_And_Validates_Rows()
        {
            const int companyId = 9606;
            using var db = GetDbContext(CreateExecutionContext(companyId));
            await EnsureCompanySeedAsync(db, companyId, "B4X");

            var svc = new XmlMigrationService(db);
            var suffix = Guid.NewGuid().ToString("N")[..5];
            var editedGroup = $"EditedGroup-{suffix}";
            var editedParty = $"EditedParty-{suffix}";
            var editedItem = $"EditedItem-{suffix}";

            // Invalid GSTIN in EditedPreview rejected before committing
            await Assert.ThrowsAsync<ValidationException>(() => svc.CommitXmlAsync(companyId, "migrator", new XmlMigrationRequestDto
            {
                FileName = "Edited.xml",
                EditedPreview = new XmlMigrationPreviewDto
                {
                    FileName = "Edited.xml",
                    Ledgers =
                    {
                        new XmlLedgerPreviewDto { Name = editedParty, Classification = "Party", PartyType = "Customer", Gstin = "BADGSTIN" }
                    }
                }
            }));
            Assert.False(await db.Parties.AnyAsync(p => p.CompanyId == companyId && p.PartyName == editedParty));

            // Valid EditedPreview commits edited fields + writes AuditLog ImportCommitted
            var res = await svc.CommitXmlAsync(companyId, "migrator", new XmlMigrationRequestDto
            {
                FileName = "Edited.xml",
                EditedPreview = new XmlMigrationPreviewDto
                {
                    FileName = "Edited.xml",
                    Groups = { new XmlGroupPreviewDto { Name = editedGroup, Nature = "Asset" } },
                    Ledgers =
                    {
                        new XmlLedgerPreviewDto
                        {
                            Name = editedParty,
                            Classification = "Party",
                            PartyType = "Customer",
                            Gstin = "24ABCDE1234F1Z5",
                            OpeningBalance = 1500m,
                            IsDebit = true
                        }
                    },
                    StockItems =
                    {
                        new XmlStockItemPreviewDto
                        {
                            Name = editedItem,
                            StockGroup = "Oils",
                            BaseUnit = "TIN",
                            HsnCode = "1508",
                            GstPercent = 5m,
                            OpeningQty = 10m,
                            OpeningRate = 900m
                        }
                    }
                }
            });

            Assert.Equal(1, res.ImportedGroups);
            Assert.Equal(1, res.ImportedParties);
            Assert.Equal(1, res.ImportedProducts);
            Assert.True(await db.AccountGroups.AnyAsync(g => g.CompanyId == companyId && g.GroupName == editedGroup));
            Assert.True(await db.Parties.AnyAsync(p => p.CompanyId == companyId && p.PartyName == editedParty && p.GSTIN == "24ABCDE1234F1Z5"));
            Assert.True(await db.Products.AnyAsync(p => p.CompanyId == companyId && p.ProductName == editedItem && p.GSTPercent == 5m));
            Assert.True(await db.AuditLogs.AnyAsync(a => a.CompanyId == companyId && a.Action == "ImportCommitted"));
        }

        [Fact]
        public async Task PrintTemplateService_CanvasLayouts_Persists_Validates_And_EnforcesGstLock()
        {
            const int companyId = 9604;
            using var db = GetDbContext(CreateExecutionContext(companyId));
            await EnsureCompanySeedAsync(db, companyId, "B4C");

            var svc = new PrintTemplateService(db);
            await svc.ResetTemplateAsync(companyId, "adminC");

            var dto = new BillPrintTemplateDto
            {
                DefaultPaperSize = "A4",
                CanvasLayouts = new Dictionary<string, CanvasPrintLayoutDto>
                {
                    ["SalesInvoice"] = new CanvasPrintLayoutDto
                    {
                        DocType = "SalesInvoice",
                        UseCustomCanvas = true,
                        PaperSize = "A4",
                        MarginMm = 8,
                        GridSizeMm = 2,
                        SnapToGrid = true,
                        Elements =
                        [
                            new CanvasElementDto
                            {
                                Id = "gst_field",
                                Type = "field",
                                Label = "Company GSTIN",
                                FieldKey = "company.gstin",
                                XMm = 12,
                                YMm = 20,
                                WMm = 80,
                                HMm = 6,
                                FontSizePt = 9,
                                IsBold = true,
                                Align = "left",
                                ColorHex = "#1e3a8a",
                                Visible = false, // Tampered: service must force true
                                LockedMandatoryGst = true
                            },
                            new CanvasElementDto
                            {
                                Id = "items_tbl",
                                Type = "table",
                                Label = "Items Table",
                                XMm = 8,
                                YMm = 70,
                                WMm = 194,
                                HMm = 100,
                                FontSizePt = 8.5,
                                Align = "left",
                                ColorHex = "#111827",
                                BorderWidthPt = 0.6,
                                BorderColorHex = "#1E3A8A",
                                Visible = true,
                                LockedMandatoryGst = true,
                                TableColumns =
                                [
                                    new CanvasTableColumnDto { Key = "item", Label = "Item", WidthWeight = 3.0, Visible = true, Align = "left" },
                                    new CanvasTableColumnDto { Key = "hsn", Label = "HSN", WidthWeight = 1.0, Visible = true, Align = "left" },
                                    new CanvasTableColumnDto { Key = "amount", Label = "Amount", WidthWeight = 1.5, Visible = true, Align = "right" }
                                ]
                            }
                        ]
                    },
                    ["ReceiptVoucher"] = new CanvasPrintLayoutDto
                    {
                        DocType = "ReceiptVoucher",
                        UseCustomCanvas = true,
                        PaperSize = "A5",
                        MarginMm = 6,
                        GridSizeMm = 2,
                        SnapToGrid = true,
                        Elements =
                        [
                            new CanvasElementDto
                            {
                                Id = "v_no",
                                Type = "field",
                                Label = "Voucher No",
                                FieldKey = "voucher.no",
                                XMm = 10,
                                YMm = 15,
                                WMm = 60,
                                HMm = 6,
                                FontSizePt = 10,
                                IsBold = true,
                                Align = "left",
                                ColorHex = "#111827"
                            }
                        ]
                    }
                }
            };

            var saved = await svc.UpdateTemplateAsync(companyId, dto, "adminC");
            Assert.NotNull(saved.CanvasLayouts);
            Assert.Equal(2, saved.CanvasLayouts!.Count);
            Assert.True(saved.CanvasLayouts["SalesInvoice"].UseCustomCanvas);
            Assert.True(saved.CanvasLayouts["SalesInvoice"].Elements[0].Visible);
            Assert.Equal("#1E3A8A", saved.CanvasLayouts["SalesInvoice"].Elements[0].ColorHex);
            Assert.Equal("ReceiptVoucher", saved.CanvasLayouts["ReceiptVoucher"].DocType);

            var reloaded = await svc.GetTemplateAsync(companyId);
            Assert.NotNull(reloaded.CanvasLayouts);
            Assert.Equal(3, reloaded.CanvasLayouts!["SalesInvoice"].Elements[1].TableColumns!.Count);

            // Invalid DocType
            await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateTemplateAsync(companyId, new BillPrintTemplateDto
            {
                CanvasLayouts = new Dictionary<string, CanvasPrintLayoutDto>
                {
                    ["UnknownDoc"] = new CanvasPrintLayoutDto { DocType = "UnknownDoc" }
                }
            }, "adminC"));

            // > 80 elements rejected
            var tooMany = Enumerable.Range(1, 81).Select(i => new CanvasElementDto
            {
                Id = $"el_{i}",
                Type = "text",
                Label = $"El {i}",
                StaticText = "Hi",
                XMm = 10,
                YMm = 10,
                WMm = 20,
                HMm = 5,
                FontSizePt = 9
            }).ToList();
            await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateTemplateAsync(companyId, new BillPrintTemplateDto
            {
                CanvasLayouts = new Dictionary<string, CanvasPrintLayoutDto>
                {
                    ["SalesInvoice"] = new CanvasPrintLayoutDto { DocType = "SalesInvoice", Elements = tooMany }
                }
            }, "adminC"));

            // Invalid hex color rejected
            await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateTemplateAsync(companyId, new BillPrintTemplateDto
            {
                CanvasLayouts = new Dictionary<string, CanvasPrintLayoutDto>
                {
                    ["SalesInvoice"] = new CanvasPrintLayoutDto
                    {
                        DocType = "SalesInvoice",
                        Elements =
                        [
                            new CanvasElementDto
                            {
                                Id = "bad_hex",
                                Type = "text",
                                XMm = 10,
                                YMm = 10,
                                WMm = 20,
                                HMm = 5,
                                FontSizePt = 9,
                                ColorHex = "blue"
                            }
                        ]
                    }
                }
            }, "adminC"));

            // Out-of-range coordinate rejected
            await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateTemplateAsync(companyId, new BillPrintTemplateDto
            {
                CanvasLayouts = new Dictionary<string, CanvasPrintLayoutDto>
                {
                    ["SalesInvoice"] = new CanvasPrintLayoutDto
                    {
                        DocType = "SalesInvoice",
                        Elements =
                        [
                            new CanvasElementDto
                            {
                                Id = "bad_xy",
                                Type = "text",
                                XMm = 450,
                                YMm = 10,
                                WMm = 20,
                                HMm = 5,
                                FontSizePt = 9
                            }
                        ]
                    }
                }
            }, "adminC"));
        }
    }
}
