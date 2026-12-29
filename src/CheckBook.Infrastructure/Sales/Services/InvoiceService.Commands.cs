using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Common.Helpers;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Sales.Services
{
    public partial class InvoiceService
    {
        public async Task<int> CreateInvoiceAsync(InvoiceCreateDto dto, int companyId, string username, bool canOverridePrice = false)
        {
            ValidateInvoiceBasic(dto);
            await _periodLockService.ValidateVoucherDateAsync(companyId, dto.InvoiceDate);
            await DocumentAuditAndNumberHelper.EnsureGstPeriodOpenAsync(_context, companyId, dto.InvoiceDate, "create an invoice");

            var ownsTransaction = _context.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _context.Database.BeginTransactionAsync() : null;
            try
            {
                var company = await _context.Companies.FirstOrDefaultAsync(c => c.Id == companyId);
                if (company == null) throw new InvalidOperationException("Company not found.");

                var currentFY = dto.FinancialYearId > 0
                    ? await _context.FinancialYears.FirstOrDefaultAsync(f => f.CompanyId == companyId && f.Id == dto.FinancialYearId && !f.IsClosed)
                        ?? throw new InvalidOperationException("Selected Financial Year not found or is closed.")
                    : await GetActiveFinancialYearAsync(companyId);
                ValidateInvoiceDate(dto.InvoiceDate, currentFY);

                var party = await ValidatePartyAsync(dto.PartyId, companyId);

                var products = await LoadAndValidateProductsAsync(dto.Items, companyId);

                if (dto.InvoiceType == "SalesReturn")
                {
                    await ValidateSalesReturnItemsAsync(dto, companyId);
                }
                else if (dto.InvoiceType == "PurchaseReturn")
                {
                    await ValidatePurchaseReturnItemsAsync(dto, companyId, products);
                }

                if (_context.Database.IsRelational() &&
                    (dto.InvoiceType == "Sales" || dto.InvoiceType == "PurchaseReturn"))
                {
                    await AcquireProductAndInventoryLocksAsync(companyId, products);
                }

                await ApplyAndValidateSalesPricingAsync(dto, companyId, products, canOverridePrice);

                bool isExportLut = dto.IsExportLut && (dto.InvoiceType == "Sales" || dto.InvoiceType == "SalesReturn");
                if (!isExportLut && (dto.Items.Any(i => i.GSTPercent > 0 || i.CessPercent > 0 || products[i.ProductId].CessPercent > 0) || (dto.AdditionalCharges?.Any(c => c.GSTPercent > 0) ?? false)))
                {
                    if (!CheckBook.Application.GST.Constants.GSTConstants.IsValidStateCode(NormalizeStateCode(company.StateCode, company.GSTNo)))
                        throw new ValidationException("Company StateCode is missing or invalid. It must be a valid 2-digit Indian GST State Code (01-38, 97).");
                    if (!CheckBook.Application.GST.Constants.GSTConstants.IsValidStateCode(NormalizeStateCode(party.StateCode, party.GSTIN)))
                        throw new ValidationException("Party StateCode is missing or invalid. It must be a valid 2-digit Indian GST State Code (01-38, 97).");
                }
                var accounts = await LoadSystemAccountsAsync(companyId, dto.InvoiceType);
                var sundryAccounts = await LoadOrCreateSundryAccountsAsync(companyId, dto.InvoiceType, dto.AdditionalCharges);

                string documentType = dto.InvoiceType switch
                {
                    "Sales" => DocumentTypes.Sales,
                    "Purchase" => DocumentTypes.Purchase,
                    "SalesReturn" => DocumentTypes.SalesReturn,
                    "PurchaseReturn" => DocumentTypes.PurchaseReturn,
                    _ => throw new InvalidOperationException("Invalid InvoiceType")
                };

                var normalizedDocNo = string.IsNullOrWhiteSpace(dto.DocumentNo) ? null : dto.DocumentNo.Trim();
                if (dto.InvoiceType == "Purchase" && !string.IsNullOrEmpty(normalizedDocNo))
                {
                    var docNoLower = normalizedDocNo.ToLower();
                    bool duplicateDocNo = await _context.Invoices.AnyAsync(i =>
                        i.CompanyId == companyId &&
                        i.PartyId == dto.PartyId &&
                        i.InvoiceType == "Purchase" &&
                        !i.IsCancelled &&
                        i.DocumentNo != null &&
                        i.DocumentNo.Trim().ToLower() == docNoLower);
                    if (duplicateDocNo)
                        throw new DuplicateDocumentNumberException($"Supplier document number '{normalizedDocNo}' already exists for this party.");
                }

                string generatedInvoiceNo;
                if (!string.IsNullOrWhiteSpace(dto.InvoiceNo))
                {
                    generatedInvoiceNo = DocumentAuditAndNumberHelper.ValidateAndNormalizeDocumentNumber(dto.InvoiceNo, "Invoice number");
                    var normalizedNoLower = generatedInvoiceNo.Trim().ToLower();
                    bool duplicateManualNo = await _context.Invoices.AnyAsync(i =>
                        i.CompanyId == companyId &&
                        i.FinancialYearId == currentFY.Id &&
                        i.InvoiceType == dto.InvoiceType &&
                        !i.IsCancelled &&
                        i.InvoiceNo.Trim().ToLower() == normalizedNoLower);
                    if (duplicateManualNo)
                        throw new DuplicateDocumentNumberException($"Invoice number '{generatedInvoiceNo}' already exists for {dto.InvoiceType} in this financial year.");
                }
                else
                {
                    generatedInvoiceNo = await _sequenceService.GetNextDocumentNumberAsync(companyId, currentFY.Id, documentType, currentFY.YearName);
                }

                var invoice = BuildInvoiceEntityAsync(dto, company, currentFY.Id, generatedInvoiceNo, username, products, party);
                await EnsureStatutoryTaxAccountsAsync(companyId, invoice, sundryAccounts);
                if (dto.DueDate.HasValue)
                {
                    invoice.DueDate = DateTime.SpecifyKind(dto.DueDate.Value, DateTimeKind.Utc);
                }
                else if (party.CreditDays > 0)
                {
                    invoice.DueDate = DateTime.SpecifyKind(dto.InvoiceDate.Date.AddDays(party.CreditDays), DateTimeKind.Utc);
                }

                _context.Invoices.Add(invoice);
                // Save changes to generate InvoiceItem IDs needed for InventoryLayers / FIFOAllocations
                await _context.SaveChangesAsync();

                invoice.WarehouseId = await WarehouseResolutionHelper.ResolveWarehouseIdAsync(_context, companyId, dto.WarehouseId);
                var totalCOGS = await UpdateInventoryAndFifoAsync(invoice, products, currentFY.Id, dto.AllowNegativeStock);

                var journal = CreateJournal(dto, companyId, currentFY.Id, invoice, party, accounts, sundryAccounts, username, generatedInvoiceNo, totalCOGS, products);
                invoice.Journal = journal;

                await _context.SaveChangesAsync();
                if (transaction != null)
                {
                    await transaction.CommitAsync();
                }

                return invoice.Id;
            }
            catch
            {
                if (transaction != null)
                {
                    await transaction.RollbackAsync();
                }
                throw;
            }
        }

        private async Task ApplyAndValidateSalesPricingAsync(
            InvoiceCreateDto dto,
            int companyId,
            System.Collections.Generic.Dictionary<int, CheckBook.Domain.Inventory.Product> products,
            bool canOverridePrice)
        {
            if (dto.InvoiceType != "Sales")
                return;

            var partyPrices = await _context.PartyPriceLists
                .Where(p => p.CompanyId == companyId && p.PartyId == dto.PartyId && p.IsActive)
                .ToDictionaryAsync(p => p.ProductId);

            foreach (var item in dto.Items)
            {
                var product = products[item.ProductId];
                decimal expectedRate = partyPrices.TryGetValue(item.ProductId, out var partyPrice) && partyPrice.CustomRate > 0m
                    ? partyPrice.CustomRate
                    : (product.SalePrice > 0m ? product.SalePrice : 0m);

                if (item.IsPriceOverridden)
                {
                    if (!canOverridePrice)
                        throw new UnauthorizedAccessException("You are not authorized to override pricing.");
                    if (string.IsNullOrWhiteSpace(item.OverrideReason))
                        throw new ArgumentException("OverrideReason is required when overriding price.");
                }
                else
                {
                    if (item.Rate <= 0m && expectedRate > 0m)
                    {
                        item.Rate = expectedRate;
                    }
                    else if (!canOverridePrice && expectedRate > 0m && Math.Abs(item.Rate - expectedRate) > 0.01m)
                    {
                        throw new UnauthorizedAccessException("You are not authorized to override pricing.");
                    }

                    var exTaxLine = Math.Round((item.Quantity * item.Rate) - item.Discount, 2, MidpointRounding.AwayFromZero);
                    if (!dto.IsExportLut && product.SalePrice > 0 && item.GSTPercent <= 0 && product.GSTPercent > 0 && (item.Amount == 0 || Math.Abs(item.Amount - exTaxLine) > 0.05m))
                    {
                        item.GSTPercent = product.GSTPercent;
                    }
                    if (!dto.IsExportLut && item.CessPercent <= 0 && product.CessPercent > 0 && item.Amount == 0)
                    {
                        item.CessPercent = product.CessPercent;
                    }
                }

                if (item.Discount > item.Quantity * item.Rate)
                    throw new ArgumentException("Discount cannot exceed line gross value.");
            }
        }

        public async Task UpdateInvoiceAsync(int id, InvoiceCreateDto dto, int companyId, string username, bool canOverridePrice = false)
        {
            ValidateInvoiceBasic(dto);
            await DocumentAuditAndNumberHelper.EnsureGstPeriodOpenAsync(_context, companyId, dto.InvoiceDate, "edit an invoice");
            await _periodLockService.ValidateVoucherDateAsync(companyId, dto.InvoiceDate);

            var ownsTransaction = _context.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _context.Database.BeginTransactionAsync() : null;
            try
            {
                if (_context.Database.IsRelational())
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync($@"
                        SELECT ""Id"" FROM ""Invoices""
                        WHERE ""Id"" = {id}
                          AND ""CompanyId"" = {companyId}
                        FOR UPDATE");
                }

                var existing = await _context.Invoices
                    .Include(i => i.Items!)
                    .Include(i => i.AdditionalCharges)
                    .Include(i => i.Journal!).ThenInclude(j => j.Lines)
                    .Include(i => i.FinancialYear)
                    .FirstOrDefaultAsync(i => i.Id == id && i.CompanyId == companyId);

                if (existing == null) throw new InvalidOperationException("Invoice not found.");
                if (existing.IsAudited)
                    throw new DocumentAuditedException("This invoice is audited and locked. Ask an Admin or SuperAdmin to unlock it before editing.");
                if (existing.IsCancelled) throw new InvalidOperationException("Cannot edit a cancelled invoice.");
                if (!string.IsNullOrWhiteSpace(existing.Irn) && !string.Equals(existing.EInvoiceStatus, "Cancelled", StringComparison.OrdinalIgnoreCase))
                    throw new BusinessException("Cannot edit an invoice with an active e-Invoice IRN. Cancel the IRN or issue a Credit/Debit Note adjustment.", "IRN_ACTIVE_LOCKED", 409);
                if (existing.FinancialYear != null && existing.FinancialYear.IsClosed)
                    throw new InvalidOperationException("Cannot edit invoice in a closed Financial Year.");

                await DocumentAuditAndNumberHelper.EnsureGstPeriodOpenAsync(_context, companyId, existing.InvoiceDate, "edit an invoice");
                await _periodLockService.ValidateVoucherDateAsync(companyId, existing.InvoiceDate);
                if (dto.InvoiceDate.Date != existing.InvoiceDate.Date)
                {
                    await DocumentAuditAndNumberHelper.EnsureGstPeriodOpenAsync(_context, companyId, dto.InvoiceDate, "move an invoice into");
                }

                var oldSnapshot = new
                {
                    existing.InvoiceNo,
                    existing.InvoiceDate,
                    existing.PartyId,
                    existing.NetAmount,
                    existing.TaxAmount,
                    existing.Remarks,
                    ItemCount = existing.Items?.Count ?? 0,
                    ItemsSummary = existing.Items?.Select(it => $"{it.ProductId}:{it.Quantity}x{it.Rate}").ToList()
                };

                var company = await _context.Companies.FirstOrDefaultAsync(c => c.Id == companyId);
                if (company == null) throw new InvalidOperationException("Company not found.");

                var currentFY = dto.FinancialYearId > 0
                    ? await _context.FinancialYears.FirstOrDefaultAsync(f => f.CompanyId == companyId && f.Id == dto.FinancialYearId && !f.IsClosed)
                        ?? throw new InvalidOperationException("Selected Financial Year not found or is closed.")
                    : await GetActiveFinancialYearAsync(companyId);
                ValidateInvoiceDate(dto.InvoiceDate, currentFY);

                var party = await ValidatePartyAsync(dto.PartyId, companyId);
                var products = await LoadAndValidateProductsAsync(dto.Items, companyId);

                if (dto.InvoiceType == "SalesReturn")
                {
                    await ValidateSalesReturnItemsAsync(dto, companyId, excludeInvoiceId: id);
                }
                else if (dto.InvoiceType == "PurchaseReturn")
                {
                    await ValidatePurchaseReturnItemsAsync(dto, companyId, products, excludeInvoiceId: id);
                }

                var unionProductIds = (existing.Items?.Select(it => it.ProductId) ?? Enumerable.Empty<int>())
                    .Concat(dto.Items.Select(it => it.ProductId))
                    .Distinct()
                    .OrderBy(pid => pid)
                    .ToList();

                var allInvolvedProducts = await _context.Products
                    .Where(p => p.CompanyId == companyId && unionProductIds.Contains(p.Id))
                    .ToDictionaryAsync(p => p.Id);

                if (_context.Database.IsRelational() && allInvolvedProducts.Count > 0)
                {
                    await AcquireProductAndInventoryLocksAsync(companyId, allInvolvedProducts, lockAllLayersForProducts: true);
                }

                await ApplyAndValidateSalesPricingAsync(dto, companyId, products, canOverridePrice);

                bool isExportLutUpd = dto.IsExportLut && (dto.InvoiceType == "Sales" || dto.InvoiceType == "SalesReturn");
                if (!isExportLutUpd && (dto.Items.Any(i => i.GSTPercent > 0 || i.CessPercent > 0 || products[i.ProductId].CessPercent > 0) || (dto.AdditionalCharges?.Any(c => c.GSTPercent > 0) ?? false)))
                {
                    if (!CheckBook.Application.GST.Constants.GSTConstants.IsValidStateCode(NormalizeStateCode(company.StateCode, company.GSTNo)))
                        throw new ValidationException("Company StateCode is missing or invalid. It must be a valid 2-digit Indian GST State Code (01-38, 97).");
                    if (!CheckBook.Application.GST.Constants.GSTConstants.IsValidStateCode(NormalizeStateCode(party.StateCode, party.GSTIN)))
                        throw new ValidationException("Party StateCode is missing or invalid. It must be a valid 2-digit Indian GST State Code (01-38, 97).");
                }

                var accounts = await LoadSystemAccountsAsync(companyId, dto.InvoiceType);
                var sundryAccounts = await LoadOrCreateSundryAccountsAsync(companyId, dto.InvoiceType, dto.AdditionalCharges);

                if (!string.IsNullOrWhiteSpace(dto.InvoiceNo) &&
                    !string.Equals(dto.InvoiceNo.Trim(), existing.InvoiceNo, StringComparison.OrdinalIgnoreCase))
                {
                    var requestedNo = DocumentAuditAndNumberHelper.ValidateAndNormalizeDocumentNumber(dto.InvoiceNo, "Invoice number");
                    var requestedNoLower = requestedNo.Trim().ToLower();
                    bool duplicateNo = await _context.Invoices.AnyAsync(i =>
                        i.CompanyId == companyId &&
                        i.FinancialYearId == existing.FinancialYearId &&
                        i.InvoiceType == existing.InvoiceType &&
                        !i.IsCancelled &&
                        i.InvoiceNo.Trim().ToLower() == requestedNoLower &&
                        i.Id != id);
                    if (duplicateNo)
                        throw new DuplicateDocumentNumberException($"Invoice number '{requestedNo}' already exists.");
                    existing.InvoiceNo = requestedNo;
                }

                var updatedDocNo = string.IsNullOrWhiteSpace(dto.DocumentNo) ? null : dto.DocumentNo.Trim();
                if (existing.InvoiceType == "Purchase" && !string.IsNullOrEmpty(updatedDocNo))
                {
                    var docNoLower = updatedDocNo.ToLower();
                    bool duplicateDocNo = await _context.Invoices.AnyAsync(i =>
                        i.CompanyId == companyId &&
                        i.PartyId == dto.PartyId &&
                        i.InvoiceType == "Purchase" &&
                        !i.IsCancelled &&
                        i.DocumentNo != null &&
                        i.DocumentNo.Trim().ToLower() == docNoLower &&
                        i.Id != id);
                    if (duplicateDocNo)
                        throw new DuplicateDocumentNumberException($"Supplier document number '{updatedDocNo}' already exists for this party.");
                }
                existing.DocumentNo = updatedDocNo;

                await ReverseInventoryAndFifoAsync(existing, companyId);
                await ReverseJournalAsync(existing, companyId, username);

                if (existing.Items != null && existing.Items.Count > 0)
                {
                    _context.InvoiceItems.RemoveRange(existing.Items);
                }
                if (existing.AdditionalCharges != null && existing.AdditionalCharges.Count > 0)
                {
                    _context.InvoiceCharges.RemoveRange(existing.AdditionalCharges);
                }
                await _context.SaveChangesAsync();

                var rebuilt = BuildInvoiceEntityAsync(dto, company, currentFY.Id, existing.InvoiceNo, username, products, party);
                existing.FinancialYearId = currentFY.Id;
                existing.PartyId = dto.PartyId;
                existing.InvoiceDate = DateTime.SpecifyKind(dto.InvoiceDate, DateTimeKind.Utc);
                if (dto.DueDate.HasValue)
                {
                    existing.DueDate = DateTime.SpecifyKind(dto.DueDate.Value, DateTimeKind.Utc);
                }
                else if (party.CreditDays > 0)
                {
                    existing.DueDate = DateTime.SpecifyKind(dto.InvoiceDate.Date.AddDays(party.CreditDays), DateTimeKind.Utc);
                }
                else
                {
                    existing.DueDate = null;
                }

                existing.IsTaxInclusive = rebuilt.IsTaxInclusive;
                existing.IsReverseCharge = rebuilt.IsReverseCharge;
                existing.IsExportLut = rebuilt.IsExportLut;
                existing.LutNumber = rebuilt.LutNumber;
                existing.AdditionalChargesTotal = rebuilt.AdditionalChargesTotal;
                existing.GrossAmount = rebuilt.GrossAmount;
                existing.DiscountAmount = rebuilt.DiscountAmount;
                existing.CGSTAmount = rebuilt.CGSTAmount;
                existing.SGSTAmount = rebuilt.SGSTAmount;
                existing.IGSTAmount = rebuilt.IGSTAmount;
                existing.CessAmount = rebuilt.CessAmount;
                existing.TaxAmount = rebuilt.TaxAmount;
                existing.NetAmount = rebuilt.NetAmount;
                existing.Remarks = dto.Remarks;
                existing.UpdatedAt = DateTime.UtcNow;
                existing.UpdatedBy = username;
                if (!string.IsNullOrWhiteSpace(existing.LastAuditUnlockReason))
                {
                    existing.RequiresReAudit = true;
                }
                existing.Items = rebuilt.Items;
                existing.AdditionalCharges = rebuilt.AdditionalCharges;

                await EnsureStatutoryTaxAccountsAsync(companyId, existing, sundryAccounts);
                await _context.SaveChangesAsync();

                existing.WarehouseId = await WarehouseResolutionHelper.ResolveWarehouseIdAsync(_context, companyId, dto.WarehouseId);
                var totalCOGS = await UpdateInventoryAndFifoAsync(existing, products, currentFY.Id, dto.AllowNegativeStock);
                var newJournal = CreateJournal(dto, companyId, currentFY.Id, existing, party, accounts, sundryAccounts, username, existing.InvoiceNo, totalCOGS, products);
                existing.Journal = newJournal;

                var newSnapshot = new
                {
                    existing.InvoiceNo,
                    existing.InvoiceDate,
                    existing.PartyId,
                    existing.NetAmount,
                    existing.TaxAmount,
                    existing.Remarks,
                    existing.RequiresReAudit,
                    ItemCount = existing.Items?.Count ?? 0,
                    ItemsSummary = existing.Items?.Select(it => $"{it.ProductId}:{it.Quantity}x{it.Rate}").ToList()
                };
                DocumentAuditAndNumberHelper.AddAuditLog(
                    _context, companyId, username, "InvoiceUpdated", "Invoice", existing.Id, oldSnapshot, newSnapshot);

                await _context.SaveChangesAsync();
                if (transaction != null)
                {
                    await transaction.CommitAsync();
                }
            }
            catch
            {
                if (transaction != null)
                {
                    await transaction.RollbackAsync();
                }
                throw;
            }
        }

        public async Task CancelInvoiceAsync(int id, int companyId, string username)
        {
            var ownsTransaction = _context.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _context.Database.BeginTransactionAsync() : null;
            try
            {
                if (_context.Database.IsRelational())
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync($@"
                        SELECT ""Id"" FROM ""Invoices""
                        WHERE ""Id"" = {id}
                          AND ""CompanyId"" = {companyId}
                        FOR UPDATE");
                }

                var invoice = await _context.Invoices
                    .Include(i => i.Items!)
                    .Include(i => i.Journal!).ThenInclude(j => j.Lines)
                    .Include(i => i.FinancialYear)
                    .FirstOrDefaultAsync(i => i.Id == id && i.CompanyId == companyId);

                if (invoice == null) throw new InvalidOperationException("Invoice not found.");
                if (invoice.IsAudited)
                    throw new DocumentAuditedException("This invoice is audited and locked and cannot be cancelled. Ask an Admin or SuperAdmin to unlock it first.");
                if (invoice.IsCancelled) throw new InvalidOperationException("Invoice is already cancelled.");
                if (!string.IsNullOrWhiteSpace(invoice.Irn) && !string.Equals(invoice.EInvoiceStatus, "Cancelled", StringComparison.OrdinalIgnoreCase))
                    throw new BusinessException("Cannot cancel an invoice with an active e-Invoice IRN. Cancel the IRN or issue a Credit/Debit Note adjustment.", "IRN_ACTIVE_LOCKED", 409);

                await DocumentAuditAndNumberHelper.EnsureGstPeriodOpenAsync(_context, companyId, invoice.InvoiceDate, "cancel an invoice");
                await _periodLockService.ValidateVoucherDateAsync(companyId, invoice.InvoiceDate);

                if (invoice.FinancialYear != null && invoice.FinancialYear.IsClosed) throw new InvalidOperationException("Cannot cancel invoice in a closed Financial Year.");

                if (_context.Database.IsRelational() && invoice.Items != null && invoice.Items.Count > 0)
                {
                    var itemProductIds = invoice.Items.Select(it => it.ProductId).Distinct().ToList();
                    var cancelProducts = await _context.Products
                        .Where(p => p.CompanyId == companyId && itemProductIds.Contains(p.Id))
                        .ToDictionaryAsync(p => p.Id);

                    if (cancelProducts.Count > 0)
                    {
                        await AcquireProductAndInventoryLocksAsync(companyId, cancelProducts, lockAllLayersForProducts: true);
                    }
                }

                await ReverseInventoryAndFifoAsync(invoice, companyId);
                await ReverseJournalAsync(invoice, companyId, username);

                invoice.IsCancelled = true;
                invoice.UpdatedAt = DateTime.UtcNow;
                invoice.UpdatedBy = username;

                await _context.SaveChangesAsync();
                if (transaction != null) await transaction.CommitAsync();
            }
            catch
            {
                if (transaction != null) await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<AuditActionResultDto> AuditInvoiceAsync(int id, int companyId, string username, string role)
        {
            var ownsTransaction = _context.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _context.Database.BeginTransactionAsync() : null;
            try
            {
                var invoice = await _context.Invoices
                    .Include(i => i.Journal)
                    .FirstOrDefaultAsync(i => i.Id == id && i.CompanyId == companyId);

                if (invoice == null)
                    throw new KeyNotFoundException("Invoice not found.");

                DocumentAuditAndNumberHelper.EnsureCanAudit(role, invoice.CreatedBy, username);

                if (!invoice.IsAudited)
                {
                    var now = DateTime.UtcNow;
                    invoice.IsAudited = true;
                    invoice.AuditedBy = username.Trim();
                    invoice.AuditedAt = now;
                    invoice.RequiresReAudit = false;

                    if (invoice.Journal != null)
                    {
                        invoice.Journal.IsAudited = true;
                        invoice.Journal.AuditedBy = invoice.AuditedBy;
                        invoice.Journal.AuditedAt = now;
                        invoice.Journal.RequiresReAudit = false;
                    }

                    DocumentAuditAndNumberHelper.AddAuditLog(
                        _context, companyId, username, "InvoiceAudited", "Invoice", invoice.Id,
                        new { IsAudited = false, invoice.InvoiceNo },
                        new { IsAudited = true, invoice.AuditedBy, invoice.AuditedAt, invoice.InvoiceNo, LinkedJournalId = invoice.JournalId });

                    await _context.SaveChangesAsync();
                }

                if (transaction != null) await transaction.CommitAsync();

                return new AuditActionResultDto
                {
                    Id = invoice.Id,
                    IsAudited = invoice.IsAudited,
                    AuditedBy = invoice.AuditedBy,
                    AuditedAt = invoice.AuditedAt,
                    LastAuditUnlockReason = invoice.LastAuditUnlockReason,
                    RequiresReAudit = invoice.RequiresReAudit,
                    LinkedJournalId = invoice.JournalId
                };
            }
            catch
            {
                if (transaction != null) await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<AuditActionResultDto> UnlockInvoiceAuditAsync(int id, int companyId, string reason, string username)
        {
            var normalizedReason = DocumentAuditAndNumberHelper.ValidateUnlockReason(reason, "Unlock");
            var ownsTransaction = _context.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _context.Database.BeginTransactionAsync() : null;
            try
            {
                var invoice = await _context.Invoices
                    .Include(i => i.Journal)
                    .FirstOrDefaultAsync(i => i.Id == id && i.CompanyId == companyId);

                if (invoice == null)
                    throw new KeyNotFoundException("Invoice not found.");

                if (invoice.IsAudited)
                {
                    var oldAuditedBy = invoice.AuditedBy;
                    invoice.IsAudited = false;
                    invoice.AuditedBy = null;
                    invoice.AuditedAt = null;
                    invoice.LastAuditUnlockReason = normalizedReason;

                    if (invoice.Journal != null)
                    {
                        invoice.Journal.IsAudited = false;
                        invoice.Journal.AuditedBy = null;
                        invoice.Journal.AuditedAt = null;
                        invoice.Journal.LastAuditUnlockReason = normalizedReason;
                    }

                    DocumentAuditAndNumberHelper.AddAuditLog(
                        _context, companyId, username, "InvoiceAuditUnlocked", "Invoice", invoice.Id,
                        new { IsAudited = true, AuditedBy = oldAuditedBy, invoice.InvoiceNo },
                        new { IsAudited = false, UnlockReason = normalizedReason, invoice.InvoiceNo, LinkedJournalId = invoice.JournalId });

                    await _context.SaveChangesAsync();
                }

                if (transaction != null) await transaction.CommitAsync();

                return new AuditActionResultDto
                {
                    Id = invoice.Id,
                    IsAudited = invoice.IsAudited,
                    AuditedBy = invoice.AuditedBy,
                    AuditedAt = invoice.AuditedAt,
                    LastAuditUnlockReason = invoice.LastAuditUnlockReason,
                    RequiresReAudit = invoice.RequiresReAudit,
                    LinkedJournalId = invoice.JournalId
                };
            }
            catch
            {
                if (transaction != null) await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<string> RenumberInvoiceAsync(int id, int companyId, string newNumber, string? reason, string username)
        {
            var normalizedNo = DocumentAuditAndNumberHelper.ValidateAndNormalizeDocumentNumber(newNumber, "Invoice number");
            var normalizedReason = string.IsNullOrWhiteSpace(reason) ? "Admin controlled renumber" : reason.Trim();

            var ownsTransaction = _context.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _context.Database.BeginTransactionAsync() : null;
            try
            {
                var invoice = await _context.Invoices
                    .Include(i => i.Journal)
                    .Include(i => i.FinancialYear)
                    .FirstOrDefaultAsync(i => i.Id == id && i.CompanyId == companyId);

                if (invoice == null)
                    throw new KeyNotFoundException("Invoice not found.");
                if (invoice.IsAudited)
                    throw new DocumentAuditedException("This invoice is audited and locked. Unlock audit before renumbering.");
                if (invoice.IsCancelled)
                    throw new InvalidOperationException("Cannot renumber a cancelled invoice.");
                if (invoice.FinancialYear != null && invoice.FinancialYear.IsClosed)
                    throw new InvalidOperationException("Cannot renumber an invoice in a closed Financial Year.");

                await _periodLockService.ValidateVoucherDateAsync(companyId, invoice.InvoiceDate);
                await DocumentAuditAndNumberHelper.EnsureGstPeriodOpenAsync(_context, companyId, invoice.InvoiceDate, "renumber an invoice");

                if (string.Equals(invoice.InvoiceNo, normalizedNo, StringComparison.Ordinal))
                {
                    if (transaction != null) await transaction.CommitAsync();
                    return invoice.InvoiceNo;
                }

                bool duplicateInv = await _context.Invoices.AnyAsync(i =>
                    i.CompanyId == companyId &&
                    i.FinancialYearId == invoice.FinancialYearId &&
                    i.InvoiceType == invoice.InvoiceType &&
                    !i.IsCancelled &&
                    i.InvoiceNo == normalizedNo &&
                    i.Id != id);
                if (duplicateInv)
                    throw new DuplicateDocumentNumberException($"Invoice number '{normalizedNo}' already exists in this financial year.");

                var oldNo = invoice.InvoiceNo;
                invoice.InvoiceNo = normalizedNo;
                invoice.UpdatedAt = DateTime.UtcNow;
                invoice.UpdatedBy = username;

                if (invoice.Journal != null)
                {
                    bool duplicateJournal = await _context.Journals.AnyAsync(j =>
                        j.CompanyId == companyId &&
                        j.FinancialYearId == invoice.FinancialYearId &&
                        j.Status == JournalStatus.Posted &&
                        j.VoucherNo == normalizedNo &&
                        j.Id != invoice.Journal.Id);
                    if (duplicateJournal)
                        throw new DuplicateDocumentNumberException($"Voucher number '{normalizedNo}' already exists in this financial year.");

                    if (invoice.Journal.Status == JournalStatus.Posted && _context.Database.IsRelational())
                    {
                        var updatedNarration = $"Auto-generated for {invoice.InvoiceType} Invoice #{normalizedNo}";
                        await _context.Journals
                            .Where(j => j.Id == invoice.Journal.Id)
                            .ExecuteUpdateAsync(s => s
                                .SetProperty(j => j.VoucherNo, normalizedNo)
                                .SetProperty(j => j.Narration, updatedNarration)
                                .SetProperty(j => j.UpdatedBy, username)
                                .SetProperty(j => j.UpdatedAt, DateTime.UtcNow));
                    }
                    else
                    {
                        invoice.Journal.VoucherNo = normalizedNo;
                    }
                }

                DocumentAuditAndNumberHelper.AddAuditLog(
                    _context, companyId, username, "InvoiceRenumbered", "Invoice", invoice.Id,
                    new { InvoiceNo = oldNo },
                    new { InvoiceNo = normalizedNo, Reason = normalizedReason, LinkedJournalId = invoice.JournalId });

                await _context.SaveChangesAsync();
                if (transaction != null) await transaction.CommitAsync();

                return normalizedNo;
            }
            catch
            {
                if (transaction != null) await transaction.RollbackAsync();
                throw;
            }
        }
    }
}
