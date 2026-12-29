using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Domain.Audit;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Persistence;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace CheckBook.Infrastructure.Masters.Services
{
    public class PurchaseBulkImportService(
        ApplicationDbContext context,
        IPartyService partyService,
        IProductService productService,
        IInvoiceService invoiceService) : IPurchaseBulkImportService
    {
        private readonly ApplicationDbContext _context = context;
        private readonly IPartyService _partyService = partyService;
        private readonly IProductService _productService = productService;
        private readonly IInvoiceService _invoiceService = invoiceService;

        private static readonly Regex MultiSpaceRegex = new(@"\s{2,}", RegexOptions.Compiled);

        private static readonly HashSet<string> PurchaseHeaderTokens = new(StringComparer.OrdinalIgnoreCase)
        {
            "billno", "invoiceno", "billnumber", "voucherno",
            "billdate", "invoicedate", "date",
            "supplier", "suppliername", "customer", "customername", "partyname", "accountname", "party",
            "productname", "product", "item", "itemname", "particulars",
            "qty", "quantity", "freeqty", "free", "rate", "purcrate", "purchrate", "price",
            "discount", "disc", "gst", "gstpercent", "tax", "amount", "netamount", "total"
        };

        public async Task<PurchaseBillBulkParseResponseDto> ParseAsync(
            int companyId,
            byte[] fileBytes,
            string fileName,
            string contentType,
            CancellationToken ct = default,
            string invoiceType = "Purchase")
        {
            var normalizedInvoiceType = string.Equals(invoiceType, "Sales", StringComparison.OrdinalIgnoreCase)
                ? "Sales"
                : "Purchase";

            if (fileBytes == null || fileBytes.Length == 0)
                throw new BusinessException("Import file is required.");
            if (fileBytes.Length > BulkImportService.MaxFileSizeBytes)
                throw new BusinessException("Import file exceeds maximum size of 15 MB.");

            var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
            List<PurchaseBillImportDto> bills;
            string detectedFormat;

            if (ext == ".pdf" || contentType.Contains("pdf", StringComparison.OrdinalIgnoreCase))
            {
                detectedFormat = "Structured PDF";
                string? ownCompanyName = string.Equals(invoiceType, "Purchase", StringComparison.OrdinalIgnoreCase)
                    ? await _context.Companies.AsNoTracking()
                        .Where(c => c.Id == companyId)
                        .Select(c => c.CompanyName)
                        .FirstOrDefaultAsync(ct)
                    : null;
                bills = StructuredBillPdfParser.Parse(fileBytes, ownCompanyName);
            }
            else if (ext == ".csv" || contentType.Contains("csv", StringComparison.OrdinalIgnoreCase))
            {
                detectedFormat = "CSV";
                bills = ParseTabular(ReadCsvRows(fileBytes));
            }
            else if (ext == ".xlsx" || contentType.Contains("spreadsheetml", StringComparison.OrdinalIgnoreCase))
            {
                detectedFormat = "Excel";
                bills = ParseTabular(ReadXlsxRows(fileBytes));
            }
            else if (ext == ".xls")
            {
                if (fileBytes.Length >= 4 &&
                    fileBytes[0] == 0x50 && fileBytes[1] == 0x4B &&
                    fileBytes[2] == 0x03 && fileBytes[3] == 0x04)
                {
                    detectedFormat = "Excel";
                    bills = ParseTabular(ReadXlsxRows(fileBytes));
                }
                else
                {
                    throw new BusinessException("Legacy binary .xls format is not supported. Please save as .xlsx, .csv, or Structured PDF.");
                }
            }
            else
            {
                throw new BusinessException($"Unsupported file format '{ext}'. Supported: .pdf, .xlsx, .xls, .csv.");
            }

            var response = new PurchaseBillBulkParseResponseDto
            {
                DetectedFormat = detectedFormat,
                Bills = bills
            };

            if (bills.Count == 0)
            {
                response.Warnings.Add("No purchase bills were detected in the uploaded file.");
                return response;
            }

            await EnrichAndValidateAsync(companyId, bills, response.Warnings, ct, normalizedInvoiceType);

            response.TotalBills = bills.Count;
            response.TotalItems = bills.Sum(b => b.Items.Count);
            response.GrandTotal = bills.Sum(b => b.GrandTotal);
            response.DuplicateCount = bills.Count(b => b.IsDuplicate);
            return response;
        }

        private async Task EnrichAndValidateAsync(
            int companyId,
            List<PurchaseBillImportDto> bills,
            List<string> warnings,
            CancellationToken ct,
            string invoiceType)
        {
            var partyType = invoiceType == "Sales" ? "Customer" : "Supplier";
            var suppliers = await _context.Parties
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive &&
                    (p.PartyType == partyType ||
                     (partyType == "Supplier" && p.AccountGroup == "Sundry Creditors") ||
                     (partyType == "Customer" && p.AccountGroup == "Sundry Debtors")))
                .Select(p => new { p.Id, p.PartyName })
                .ToListAsync(ct);

            var supplierMap = new Dictionary<string, (int Id, string Name)>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in suppliers)
            {
                var key = NormalizeKey(s.PartyName);
                supplierMap.TryAdd(key, (s.Id, s.PartyName));
            }

            var products = await _context.Products
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .Select(p => new { p.Id, p.ProductName, p.Description })
                .ToListAsync(ct);

            var productMap = new Dictionary<string, (int Id, string Name)>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in products)
            {
                var key = NormalizeKey(p.ProductName);
                productMap.TryAdd(key, (p.Id, p.ProductName));
                if (!string.IsNullOrWhiteSpace(p.Description))
                {
                    foreach (var alias in p.Description.Split('|', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var trimmedAlias = alias.Trim();
                        if (!string.IsNullOrEmpty(trimmedAlias))
                            productMap.TryAdd(NormalizeKey(trimmedAlias), (p.Id, p.ProductName));
                    }
                }
            }

            var existingPurchases = await _context.Invoices
                .AsNoTracking()
                .Where(i => i.CompanyId == companyId && i.InvoiceType == invoiceType && !i.IsCancelled)
                .Select(i => new { i.InvoiceNo, i.DocumentNo, i.PartyId })
                .ToListAsync(ct);

            var existingByPartyAndNo = existingPurchases
                .Select(x => $"{x.PartyId}|{NormalizeKey(invoiceType == "Purchase" && !string.IsNullOrWhiteSpace(x.DocumentNo) ? x.DocumentNo : x.InvoiceNo)}")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var existingByNo = existingPurchases
                .Select(x => NormalizeKey(invoiceType == "Purchase" && !string.IsNullOrWhiteSpace(x.DocumentNo) ? x.DocumentNo : x.InvoiceNo))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var openFys = await _context.FinancialYears
                .AsNoTracking()
                .Where(f => f.CompanyId == companyId && !f.IsClosed)
                .Select(f => new { f.StartDate, f.EndDate })
                .ToListAsync(ct);

            foreach (var bill in bills)
            {
                var supKey = NormalizeKey(bill.SupplierName);
                if (supplierMap.TryGetValue(supKey, out var sup))
                {
                    bill.MatchedSupplierId = sup.Id;
                    bill.MatchedSupplierName = sup.Name;
                    bill.IsNewSupplier = false;
                }
                else
                {
                    bill.IsNewSupplier = true;
                }

                foreach (var item in bill.Items)
                {
                    var prodKey = NormalizeKey(item.ProductName);
                    if (productMap.TryGetValue(prodKey, out var prod))
                    {
                        item.MatchedProductId = prod.Id;
                        item.MatchedProductName = prod.Name;
                        item.IsNewProduct = false;
                    }
                    else
                    {
                        item.IsNewProduct = true;
                    }
                }

                var normNo = NormalizeKey(bill.BillNo);
                if (!string.IsNullOrEmpty(normNo) &&
                    ((bill.MatchedSupplierId.HasValue && existingByPartyAndNo.Contains($"{bill.MatchedSupplierId.Value}|{normNo}")) ||
                     (invoiceType != "Purchase" && existingByNo.Contains(normNo))))
                {
                    bill.IsDuplicate = true;
                    bill.DuplicateReason = $"{invoiceType} bill '{bill.BillNo}' already exists";
                }

                var d = bill.BillDate.Date;
                bool inFy = openFys.Any(f => f.StartDate.Date <= d && f.EndDate.Date >= d);
                if (!inFy)
                {
                    bill.ValidationError = $"Bill date {bill.BillDate:dd/MM/yyyy} is outside open Financial Year(s).";
                    warnings.Add($"Bill {bill.BillNo}: {bill.ValidationError}");
                }
            }
        }

        public async Task<PurchaseBillBulkCommitResponseDto> CommitAsync(
            int companyId,
            string username,
            PurchaseBillBulkCommitRequestDto request,
            CancellationToken ct = default,
            string invoiceType = "Purchase")
        {
            var normalizedInvoiceType = string.Equals(invoiceType, "Sales", StringComparison.OrdinalIgnoreCase)
                ? "Sales"
                : "Purchase";
            var partyType = normalizedInvoiceType == "Sales" ? "Customer" : "Supplier";

            var response = new PurchaseBillBulkCommitResponseDto();
            if (request.Bills == null || request.Bills.Count == 0)
                return response;

            var company = await _context.Companies
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == companyId, ct);
            var defaultStateCode = !string.IsNullOrWhiteSpace(company?.StateCode) ? company.StateCode : "24";

            var warehouses = await _context.Warehouses
                .AsNoTracking()
                .Where(w => w.CompanyId == companyId && w.IsActive)
                .OrderBy(w => w.Id)
                .ToListAsync(ct);
            var defaultWarehouse = warehouses.FirstOrDefault(w =>
                w.WarehouseName.Contains("Main", StringComparison.OrdinalIgnoreCase)) ?? warehouses.FirstOrDefault();
            if (defaultWarehouse == null)
                throw new BusinessException("No active warehouse found. Please create a warehouse before importing purchases.");

            var openFys = await _context.FinancialYears
                .AsNoTracking()
                .Where(f => f.CompanyId == companyId && !f.IsClosed)
                .OrderByDescending(f => f.IsCurrent)
                .ThenByDescending(f => f.StartDate)
                .ToListAsync(ct);

            var supplierMap = (await _context.Parties
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive &&
                    (p.PartyType == partyType ||
                     (partyType == "Supplier" && p.AccountGroup == "Sundry Creditors") ||
                     (partyType == "Customer" && p.AccountGroup == "Sundry Debtors")))
                .Select(p => new { p.Id, p.PartyName })
                .ToListAsync(ct))
                .GroupBy(x => NormalizeKey(x.PartyName))
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
            var validSupplierIds = supplierMap.Values.ToHashSet();

            var products = await _context.Products
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .Select(p => new { p.Id, p.ProductName, p.Description })
                .ToListAsync(ct);
            var productMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in products)
            {
                productMap.TryAdd(NormalizeKey(p.ProductName), p.Id);
                if (!string.IsNullOrWhiteSpace(p.Description))
                {
                    foreach (var alias in p.Description.Split('|', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var trimmedAlias = alias.Trim();
                        if (!string.IsNullOrEmpty(trimmedAlias))
                            productMap.TryAdd(NormalizeKey(trimmedAlias), p.Id);
                    }
                }
            }
            var validProductIds = productMap.Values.ToHashSet();

            var existingInvoices = await _context.Invoices
                .AsNoTracking()
                .Where(i => i.CompanyId == companyId && i.InvoiceType == normalizedInvoiceType && !i.IsCancelled)
                .Select(i => new { i.PartyId, i.InvoiceNo, i.DocumentNo })
                .ToListAsync(ct);

            var existingBillNos = existingInvoices
                .Select(i => NormalizeKey(i.InvoiceNo))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var existingPurchaseDocKeys = existingInvoices
                .Select(i => $"{i.PartyId}|{NormalizeKey(string.IsNullOrWhiteSpace(i.DocumentNo) ? i.InvoiceNo : i.DocumentNo)}")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var ownsTransaction = _context.Database.CurrentTransaction == null && _context.Database.IsRelational();
            await using var transaction = ownsTransaction
                ? await _context.Database.BeginTransactionAsync(ct)
                : null;

            try
            {
                int billIdx = 0;
                foreach (var bill in request.Bills)
                {
                    var savepoint = (transaction != null && !request.AtomicAllOrNothing)
                        ? $"bill_{billIdx++}"
                        : null;
                    if (savepoint != null)
                        await transaction!.CreateSavepointAsync(savepoint, ct);

                    try
                    {
                        var normBillNo = NormalizeKey(bill.BillNo);
                        if (string.IsNullOrWhiteSpace(bill.BillNo))
                        {
                            response.SkippedCount++;
                            response.Errors.Add("Bill number is required.");
                            continue;
                        }

                        if (string.IsNullOrWhiteSpace(bill.SupplierName))
                        {
                            response.SkippedCount++;
                            response.Errors.Add($"Bill {bill.BillNo}: Party name is required.");
                            continue;
                        }

                        if (bill.IsDuplicate || (normalizedInvoiceType != "Purchase" && !string.IsNullOrEmpty(normBillNo) && existingBillNos.Contains(normBillNo)))
                        {
                            response.SkippedCount++;
                            continue;
                        }

                        if (bill.Items == null || bill.Items.Count == 0)
                        {
                            response.SkippedCount++;
                            response.Errors.Add($"Bill {bill.BillNo}: No line items.");
                            continue;
                        }

                        if (bill.BillDate.Year < 2000 || bill.BillDate.Year > 2100)
                        {
                            response.SkippedCount++;
                            response.Errors.Add($"Bill {bill.BillNo}: Invalid bill date.");
                            continue;
                        }

                        var billDate = DateTime.SpecifyKind(bill.BillDate.Date, DateTimeKind.Utc);
                        var fy = openFys.FirstOrDefault(f => f.StartDate.Date <= billDate && f.EndDate.Date >= billDate);
                        if (fy == null)
                        {
                            response.SkippedCount++;
                            response.Errors.Add($"Bill {bill.BillNo}: Date {billDate:dd/MM/yyyy} is outside any open Financial Year.");
                            continue;
                        }

                        string? itemValidationError = null;
                        foreach (var item in bill.Items)
                        {
                            if (string.IsNullOrWhiteSpace(item.ProductName))
                            {
                                itemValidationError = $"Bill {bill.BillNo}: Item product name is required.";
                                break;
                            }
                            if (item.Quantity <= 0m)
                            {
                                itemValidationError = $"Bill {bill.BillNo}: Item '{item.ProductName}' quantity must be greater than 0.";
                                break;
                            }
                            if (item.FreeQuantity < 0m || item.Rate < 0m || item.Discount < 0m)
                            {
                                itemValidationError = $"Bill {bill.BillNo}: Item '{item.ProductName}' free qty, rate, and discount cannot be negative.";
                                break;
                            }
                            if (item.GstPercent < 0m || item.GstPercent > 28m)
                            {
                                itemValidationError = $"Bill {bill.BillNo}: Item '{item.ProductName}' GST % must be between 0 and 28.";
                                break;
                            }
                        }

                        if (itemValidationError != null)
                        {
                            response.SkippedCount++;
                            response.Errors.Add(itemValidationError);
                            continue;
                        }

                        int partyId;
                        (string Key, int Id)? pendingSupplier = null;
                        var pendingProducts = new List<(string Key, int Id)>();
                        var supKey = NormalizeKey(bill.SupplierName);
                        if (bill.MatchedSupplierId.HasValue && bill.MatchedSupplierId.Value > 0 && validSupplierIds.Contains(bill.MatchedSupplierId.Value))
                        {
                            partyId = bill.MatchedSupplierId.Value;
                        }
                        else if (supplierMap.TryGetValue(supKey, out var foundSupId))
                        {
                            partyId = foundSupId;
                        }
                        else
                        {
                            if (!request.AutoCreateMissingMasters)
                            {
                                response.SkippedCount++;
                                response.Errors.Add($"Bill {bill.BillNo}: Supplier '{bill.SupplierName}' not found.");
                                continue;
                            }

                            var createdParty = await _partyService.CreatePartyAsync(new PartyCreateDto
                            {
                                CompanyId = companyId,
                                PartyName = CollapseSpaces(bill.SupplierName),
                                PartyType = partyType,
                                StateCode = defaultStateCode,
                                RegistrationType = RegistrationType.Unregistered
                            }, username);
                            partyId = createdParty.Id;
                            pendingSupplier = (supKey, partyId);
                        }

                        if (normalizedInvoiceType == "Purchase" && !string.IsNullOrEmpty(normBillNo) &&
                            existingPurchaseDocKeys.Contains($"{partyId}|{normBillNo}"))
                        {
                            if (savepoint != null)
                                await transaction!.RollbackToSavepointAsync(savepoint, ct);
                            _context.ChangeTracker.Clear();
                            response.SkippedCount++;
                            continue;
                        }

                        var invoiceItems = new List<InvoiceItemCreateDto>(bill.Items.Count);
                        bool missingProduct = false;
                        foreach (var item in bill.Items)
                        {
                            int productId;
                            var prodKey = NormalizeKey(item.ProductName);
                            if (item.MatchedProductId.HasValue && item.MatchedProductId.Value > 0 && validProductIds.Contains(item.MatchedProductId.Value))
                            {
                                productId = item.MatchedProductId.Value;
                            }
                            else if (productMap.TryGetValue(prodKey, out var foundProdId))
                            {
                                productId = foundProdId;
                            }
                            else if (pendingProducts.FirstOrDefault(p => string.Equals(p.Key, prodKey, StringComparison.OrdinalIgnoreCase)) is { Id: > 0 } billCreatedProd)
                            {
                                productId = billCreatedProd.Id;
                            }
                            else
                            {
                                if (!request.AutoCreateMissingMasters)
                                {
                                    response.Errors.Add($"Bill {bill.BillNo}: Product '{item.ProductName}' not found.");
                                    missingProduct = true;
                                    break;
                                }

                                var createdProdId = await _productService.CreateProductAsync(new ProductCreateDto
                                {
                                    ProductCode = $"PRD-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                                    ProductName = CollapseSpaces(item.ProductName),
                                    HSNCode = item.HsnCode?.Trim() ?? string.Empty,
                                    Unit = "PCS",
                                    PurchasePrice = item.Rate,
                                    SalePrice = item.Rate,
                                    GSTPercent = item.GstPercent,
                                    IsStockItem = true
                                }, companyId);
                                productId = createdProdId;
                                pendingProducts.Add((prodKey, productId));
                            }

                            var itemGross = Math.Round(item.Quantity * item.Rate, 2, MidpointRounding.AwayFromZero);
                            var itemDiscount = Math.Round(item.Discount, 2, MidpointRounding.AwayFromZero);
                            var taxableAmount = Math.Max(0m, itemGross - itemDiscount);
                            var gstPercent = item.GstPercent > 0m ? item.GstPercent : 0m;
                            var itemTax = gstPercent > 0m
                                ? Math.Round(taxableAmount * (gstPercent / 200m), 2, MidpointRounding.AwayFromZero) * 2m
                                : 0m;
                            var computedAmount = taxableAmount + itemTax;
                            var lineAmount = (item.NetAmount > 0m && Math.Abs(computedAmount - item.NetAmount) <= 0.05m)
                                ? item.NetAmount
                                : computedAmount;

                            invoiceItems.Add(new InvoiceItemCreateDto
                            {
                                ProductId = productId,
                                Quantity = item.Quantity,
                                FreeQuantity = item.FreeQuantity,
                                Rate = item.Rate,
                                Discount = itemDiscount,
                                GSTPercent = gstPercent,
                                Amount = lineAmount,
                                IsPriceOverridden = true,
                                OverrideReason = $"Offline Bulk {normalizedInvoiceType} Import"
                            });
                        }

                        if (missingProduct || invoiceItems.Count == 0)
                        {
                            if (savepoint != null)
                                await transaction!.RollbackToSavepointAsync(savepoint, ct);
                            _context.ChangeTracker.Clear();
                            response.SkippedCount++;
                            continue;
                        }

                        var invoiceDto = new InvoiceCreateDto
                        {
                            CompanyId = companyId,
                            FinancialYearId = fy.Id,
                            WarehouseId = defaultWarehouse.Id,
                            InvoiceType = normalizedInvoiceType,
                            InvoiceNo = normalizedInvoiceType == "Purchase" ? string.Empty : bill.BillNo.Trim(),
                            DocumentNo = normalizedInvoiceType == "Purchase" ? bill.BillNo.Trim() : null,
                            InvoiceDate = billDate,
                            PartyId = partyId,
                            PlaceOfSupply = defaultStateCode,
                            Remarks = $"Offline Bulk Import · Bill {bill.BillNo}",
                            AllowNegativeStock = normalizedInvoiceType == "Sales" && request.AllowNegativeStock,
                            Items = invoiceItems
                        };

                        await _invoiceService.CreateInvoiceAsync(invoiceDto, companyId, username, canOverridePrice: true);
                        if (pendingSupplier.HasValue)
                        {
                            supplierMap[pendingSupplier.Value.Key] = pendingSupplier.Value.Id;
                            validSupplierIds.Add(pendingSupplier.Value.Id);
                            response.CreatedSuppliersCount++;
                        }
                        foreach (var (pKey, pId) in pendingProducts)
                        {
                            productMap[pKey] = pId;
                            validProductIds.Add(pId);
                            response.CreatedProductsCount++;
                        }
                        response.ImportedCount++;
                        if (!string.IsNullOrEmpty(normBillNo))
                        {
                            if (normalizedInvoiceType == "Purchase")
                                existingPurchaseDocKeys.Add($"{partyId}|{normBillNo}");
                            else
                                existingBillNos.Add(normBillNo);
                        }
                    }
                    catch (Exception ex)
                    {
                        if (savepoint != null)
                            await transaction!.RollbackToSavepointAsync(savepoint, ct);
                        _context.ChangeTracker.Clear();
                        response.SkippedCount++;
                        response.Errors.Add($"Bill {bill.BillNo}: {ex.Message}");
                    }
                }

                if (request.AtomicAllOrNothing && response.Errors.Count > 0)
                    throw new ValidationException(string.Join("; ", response.Errors));

                _context.AuditLogs.Add(new AuditLog
                {
                    CompanyId = companyId,
                    Username = username,
                    ActorId = username,
                    ActorType = ActorType.User,
                    Action = "ImportCommitted",
                    EntityType = $"{normalizedInvoiceType}Invoice",
                    EntityId = companyId,
                    NewValues = JsonSerializer.Serialize(new
                    {
                        importType = $"{normalizedInvoiceType}Bills",
                        importedCount = response.ImportedCount,
                        skippedCount = response.SkippedCount,
                        createdSuppliersCount = response.CreatedSuppliersCount,
                        createdProductsCount = response.CreatedProductsCount,
                        errorsCount = response.Errors.Count
                    }),
                    Timestamp = DateTime.UtcNow
                });
                await _context.SaveChangesAsync(ct);

                if (transaction != null)
                    await transaction.CommitAsync(ct);

                return response;
            }
            catch
            {
                if (transaction != null)
                    await transaction.RollbackAsync(ct);
                throw;
            }
        }

        private static List<PurchaseBillImportDto> ParseTabular(List<List<string>> rawRows)
        {
            if (rawRows.Count < 2)
                throw new BusinessException("File must contain a header row and at least one data row.");

            int headerIdx = -1;
            int nonEmptyScanned = 0;
            List<string>? headers = null;

            for (int i = 0; i < rawRows.Count; i++)
            {
                var row = rawRows[i];
                if (row.All(string.IsNullOrWhiteSpace)) continue;
                nonEmptyScanned++;

                var norm = row.Select(NormalizeHeader).ToList();
                int matches = norm.Count(h => !string.IsNullOrEmpty(h) && PurchaseHeaderTokens.Contains(h));
                if (matches >= 2)
                {
                    headerIdx = i;
                    headers = norm;
                    break;
                }

                if (nonEmptyScanned >= 15) break;
            }

            if (headerIdx == -1)
            {
                headerIdx = 0;
                headers = rawRows[0].Select(NormalizeHeader).ToList();
            }

            var billsMap = new Dictionary<string, PurchaseBillImportDto>(StringComparer.OrdinalIgnoreCase);
            var orderedKeys = new List<string>();

            for (int r = headerIdx + 1; r < rawRows.Count; r++)
            {
                var cells = rawRows[r];
                if (cells.All(string.IsNullOrWhiteSpace)) continue;

                string Get(params string[] keys)
                {
                    foreach (var key in keys)
                    {
                        for (int c = 0; c < headers!.Count && c < cells.Count; c++)
                        {
                            if (headers[c] == key && !string.IsNullOrWhiteSpace(cells[c]))
                                return cells[c].Trim();
                        }
                    }
                    return string.Empty;
                }

                decimal GetDec(params string[] keys)
                {
                    var raw = Get(keys).Replace(",", "").Replace("₹", "").Replace("%", "").Trim();
                    return decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var val) ? val : 0m;
                }

                var billNo = Get("billno", "invoiceno", "billnumber", "voucherno");
                var supplier = Get("supplier", "suppliername", "customer", "customername", "partyname", "accountname", "party");
                var product = Get("productname", "product", "item", "itemname", "particulars");
                if (string.IsNullOrWhiteSpace(product)) continue;

                if (string.IsNullOrWhiteSpace(billNo)) billNo = $"IMP-{r + 1}";
                if (string.IsNullOrWhiteSpace(supplier)) supplier = "Unknown Supplier";

                var dateRaw = Get("billdate", "invoicedate", "date");
                var billDate = ParseFlexibleDate(dateRaw);

                var qty = GetDec("qty", "quantity");
                if (qty <= 0m) qty = 1m;
                var freeQty = GetDec("freeqty", "free");
                var rate = GetDec("rate", "purcrate", "purchrate", "price");
                var discount = GetDec("discount", "disc");
                var gst = GetDec("gstpercent", "gst", "tax");
                var netAmount = GetDec("netamount", "amount", "total");
                if (netAmount <= 0m)
                {
                    var taxable = Math.Max(0m, (qty * rate) - discount);
                    netAmount = taxable + (taxable * gst / 100m);
                }

                var key = $"{NormalizeKey(supplier)}|{NormalizeKey(billNo)}|{billDate:yyyy-MM-dd}";
                if (!billsMap.TryGetValue(key, out var bill))
                {
                    bill = new PurchaseBillImportDto
                    {
                        BillNo = billNo,
                        BillDate = billDate,
                        SupplierName = CollapseSpaces(supplier)
                    };
                    billsMap[key] = bill;
                    orderedKeys.Add(key);
                }

                bill.Items.Add(new PurchaseBillImportItemDto
                {
                    ProductName = CollapseSpaces(product),
                    HsnCode = Get("hsncode", "hsn"),
                    Quantity = qty,
                    FreeQuantity = freeQty,
                    Rate = rate,
                    Discount = discount,
                    GstPercent = gst,
                    NetAmount = netAmount
                });
            }

            var result = new List<PurchaseBillImportDto>(orderedKeys.Count);
            foreach (var k in orderedKeys)
            {
                var b = billsMap[k];
                b.GrandTotal = b.Items.Sum(i => i.NetAmount);
                result.Add(b);
            }
            return result;
        }

        private static List<List<string>> ReadXlsxRows(byte[] fileBytes)
        {
            using var ms = new MemoryStream(fileBytes);
            using var wb = new XLWorkbook(ms);
            var ws = wb.Worksheets.FirstOrDefault()
                ?? throw new BusinessException("Excel workbook contains no worksheets.");
            var range = ws.RangeUsed();
            if (range == null) return new List<List<string>>();

            var rows = new List<List<string>>(range.RowCount());
            int cols = range.ColumnCount();
            for (int r = 1; r <= range.RowCount(); r++)
            {
                var row = new List<string>(cols);
                for (int c = 1; c <= cols; c++)
                {
                    var cell = range.Cell(r, c);
                    row.Add(cell.Value.IsNumber
                        ? cell.Value.GetNumber().ToString(CultureInfo.InvariantCulture)
                        : cell.GetFormattedString().Trim());
                }
                rows.Add(row);
            }
            return rows;
        }

        private static List<List<string>> ReadCsvRows(byte[] fileBytes)
        {
            var text = Encoding.UTF8.GetString(fileBytes);
            var lines = text.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
            var rows = new List<List<string>>(lines.Length);
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                rows.Add(ParseCsvLine(line));
            }
            return rows;
        }

        private static List<string> ParseCsvLine(string line)
        {
            var cells = new List<string>();
            var current = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (ch == '"')
                {
                    if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else inQuotes = !inQuotes;
                }
                else if (ch == ',' && !inQuotes)
                {
                    cells.Add(current.ToString().Trim());
                    current.Clear();
                }
                else current.Append(ch);
            }
            cells.Add(current.ToString().Trim());
            return cells;
        }

        private static DateTime ParseFlexibleDate(string raw)
        {
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var formats = new[] { "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "yyyy-MM-dd", "MM/dd/yyyy" };
                if (DateTime.TryParseExact(raw.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ||
                    DateTime.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                {
                    return DateTime.SpecifyKind(dt.Date, DateTimeKind.Utc);
                }
            }
            return DateTime.UtcNow.Date;
        }

        private static string NormalizeHeader(string header)
        {
            var sb = new StringBuilder(header.Length);
            foreach (var ch in header)
            {
                if (char.IsLetterOrDigit(ch))
                    sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        private static string CollapseSpaces(string input)
            => MultiSpaceRegex.Replace(input.Trim(), " ");

        private static string NormalizeKey(string input)
            => CollapseSpaces(input).ToUpperInvariant();
    }
}
