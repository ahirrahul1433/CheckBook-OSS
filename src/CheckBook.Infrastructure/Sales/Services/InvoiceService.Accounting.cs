using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Common.Helpers;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Sales.Services
{
    public partial class InvoiceService
    {
        private void ValidateInvoiceBasic(InvoiceCreateDto dto)
        {
            DateValidationHelper.ValidateRequiredDate(dto.InvoiceDate, "InvoiceDate");
            DateValidationHelper.ValidateOptionalDate(dto.DueDate, "DueDate");

            if (dto.Items.Any(i => i.Quantity <= 0 || i.FreeQuantity < 0 || i.Discount < 0))
                throw new ArgumentException("Invalid item values. Quantity must be > 0. FreeQuantity and Discount must be >= 0.");

            foreach (var item in dto.Items)
            {
                DateValidationHelper.ValidateOptionalDate(item.MfgDate, "MfgDate");
                DateValidationHelper.ValidateOptionalDate(item.ExpiryDate, "ExpiryDate");
            }

            if (dto.InvoiceType == "SalesReturn" || dto.InvoiceType == "PurchaseReturn")
            {
                if (string.IsNullOrWhiteSpace(dto.NoteReason))
                    throw new ArgumentException("NoteReason is required for returns.");
            }
        }

        private async Task<FinancialYear> GetActiveFinancialYearAsync(int companyId)
        {
            var fy = await _context.FinancialYears.FirstOrDefaultAsync(f => f.CompanyId == companyId && f.IsCurrent);
            if (fy == null) throw new InvalidOperationException("No active Financial Year found for this company.");
            if (fy.IsClosed) throw new InvalidOperationException("Current Financial Year is closed.");
            return fy;
        }

        private void ValidateInvoiceDate(DateTime date, FinancialYear fy)
        {
            if (date < fy.StartDate || date > fy.EndDate)
                throw new ArgumentException("Invoice Date must be within the current Financial Year.");
        }

        private async Task<Party> ValidatePartyAsync(int partyId, int companyId)
        {
            var party = await _context.Parties.FirstOrDefaultAsync(x => x.Id == partyId && x.CompanyId == companyId && x.IsActive);
            if (party == null) throw new KeyNotFoundException("Party not found or inactive.");

            var account = await _context.Accounts
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(a => a.CompanyId == companyId && a.Id == party.AccountId);
            if (account == null || !account.IsActive)
            {
                throw new BusinessException(
                    $"Account '{account?.AccountName ?? party.PartyName}' is inactive and cannot be used for invoicing.",
                    "ACCOUNT_INACTIVE",
                    400);
            }

            return party;
        }

        private async Task<Dictionary<int, Product>> LoadAndValidateProductsAsync(IEnumerable<InvoiceItemCreateDto> items, int companyId)
        {
            var productIds = items.Select(x => x.ProductId).Distinct().ToList();
            var products = await _context.Products
                .IgnoreQueryFilters()
                .Where(p => p.CompanyId == companyId && productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id);
            if (products.Count != productIds.Count) throw new KeyNotFoundException("One or more products not found.");

            var inactive = products.Values.FirstOrDefault(p => !p.IsActive);
            if (inactive != null)
            {
                throw new BusinessException(
                    $"Product '{inactive.ProductName}' is inactive and cannot be billed.",
                    "PRODUCT_INACTIVE",
                    400);
            }

            return products;
        }

        private static readonly string[] SystemAccountCodes =
        [
            "INC001", "EXP001", "INC002", "EXP002",
            "AST007", "AST008", "AST009",
            "LIA005", "LIA006", "LIA007",
            "INC003", "AST003", "EXP006", "AST001"
        ];

        private async Task<Dictionary<string, Account?>> LoadSystemAccountsAsync(int companyId, string invoiceType)
        {
            var candidates = await _context.Accounts
                .Where(a => a.CompanyId == companyId &&
                            (SystemAccountCodes.Contains(a.AccountCode) ||
                             (a.IsActive && (a.AccountGroup == "Cash-in-hand" || a.AccountName == "Cash"))))
                .ToListAsync();

            Account? FindByCode(string code) => candidates.FirstOrDefault(a => a.AccountCode == code);

            var accs = new Dictionary<string, Account?>
            {
                ["Sales"] = FindByCode("INC001"),
                ["Purchase"] = FindByCode("EXP001"),
                ["InputCGST"] = FindByCode("AST007"),
                ["InputSGST"] = FindByCode("AST008"),
                ["InputIGST"] = FindByCode("AST009"),
                ["OutputCGST"] = FindByCode("LIA005"),
                ["OutputSGST"] = FindByCode("LIA006"),
                ["OutputIGST"] = FindByCode("LIA007"),
                ["RoundOff"] = FindByCode("INC003"),
                ["Inventory"] = FindByCode("AST003"),
                ["COGS"] = FindByCode("EXP006"),
                ["Cash"] = candidates.FirstOrDefault(a =>
                    a.IsActive &&
                    (a.AccountCode == "AST001" || a.AccountGroup == "Cash-in-hand" || a.AccountName == "Cash"))
            };
            accs["SalesReturn"] = FindByCode("INC002") ?? accs["Sales"];
            accs["PurchaseReturn"] = FindByCode("EXP002") ?? accs["Purchase"];

            if (invoiceType == "Sales" && accs["Sales"] == null) throw new InvalidOperationException("Sales Account not configured (INC001).");
            if (invoiceType == "Purchase" && accs["Purchase"] == null) throw new InvalidOperationException("Purchase Account not configured (EXP001).");
            if (invoiceType == "SalesReturn" && accs["SalesReturn"] == null) throw new InvalidOperationException("Sales Return Account not configured (INC002 or INC001).");
            if (invoiceType == "PurchaseReturn" && accs["PurchaseReturn"] == null) throw new InvalidOperationException("Purchase Return Account not configured (EXP002 or EXP001).");

            if (accs["Inventory"] == null) throw new InvalidOperationException("Inventory Asset Account not configured (AST003).");
            if (accs["COGS"] == null) throw new InvalidOperationException("Cost of Goods Sold Account not configured (EXP006).");

            return accs;
        }

        private static string NormalizeChargeType(string? chargeType)
        {
            if (string.IsNullOrWhiteSpace(chargeType)) return "Other";
            var norm = chargeType.Trim();
            if (norm.Equals("Freight", StringComparison.OrdinalIgnoreCase)) return "Freight";
            if (norm.Equals("Packing", StringComparison.OrdinalIgnoreCase)) return "Packing";
            if (norm.Equals("Hamali", StringComparison.OrdinalIgnoreCase)) return "Hamali";
            if (norm.Equals("TCS", StringComparison.OrdinalIgnoreCase)) return "TCS";
            return "Other";
        }

        private async Task<Dictionary<string, Account>> LoadOrCreateSundryAccountsAsync(
            int companyId,
            string invoiceType,
            List<InvoiceChargeDto>? charges)
        {
            var result = new Dictionary<string, Account>(StringComparer.OrdinalIgnoreCase);
            if (charges == null || charges.Count == 0) return result;

            bool isSalesSide = invoiceType == "Sales" || invoiceType == "SalesReturn";
            var types = charges.Where(c => c.Amount != 0).Select(c => NormalizeChargeType(c.ChargeType)).Distinct().ToList();
            if (types.Count == 0) return result;

            var existingAccounts = await _context.Accounts
                .Where(a => a.CompanyId == companyId && a.IsActive)
                .ToListAsync();

            bool addedAny = false;
            foreach (var type in types)
            {
                var (code, name, group, nature) = type switch
                {
                    "Freight" => ("INC004", "Freight & Forwarding", isSalesSide ? "Indirect Incomes" : "Indirect Expenses", isSalesSide ? AccountNature.Credit : AccountNature.Debit),
                    "Packing" => ("INC005", "Packing Charges", isSalesSide ? "Indirect Incomes" : "Indirect Expenses", isSalesSide ? AccountNature.Credit : AccountNature.Debit),
                    "Hamali" => ("INC006", "Hamali Charges", isSalesSide ? "Indirect Incomes" : "Indirect Expenses", isSalesSide ? AccountNature.Credit : AccountNature.Debit),
                    "TCS" => ("LIA008", "TCS Payable", "Duties & Taxes", AccountNature.Credit),
                    _ => ("INC007", "Other Charges", isSalesSide ? "Indirect Incomes" : "Indirect Expenses", isSalesSide ? AccountNature.Credit : AccountNature.Debit)
                };

                var acc = existingAccounts.FirstOrDefault(a =>
                    string.Equals(a.AccountName, name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a.AccountCode, code, StringComparison.OrdinalIgnoreCase));

                if (acc == null)
                {
                    acc = new Account
                    {
                        CompanyId = companyId,
                        AccountCode = code,
                        AccountName = name,
                        AccountGroup = group,
                        Nature = nature,
                        IsSystem = false,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    };
                    _context.Accounts.Add(acc);
                    existingAccounts.Add(acc);
                    addedAny = true;
                }

                result[type] = acc;
            }

            if (addedAny)
            {
                await _context.SaveChangesAsync();
            }

            return result;
        }

        private async Task EnsureStatutoryTaxAccountsAsync(
            int companyId,
            Invoice invoice,
            Dictionary<string, Account> specialAccounts)
        {
            var required = new List<(string key, string code, string name, string group, AccountNature nature)>();
            bool isSalesSide = invoice.InvoiceType == "Sales" || invoice.InvoiceType == "SalesReturn";

            if (invoice.CessAmount > 0m)
            {
                if (isSalesSide)
                    required.Add(("OutputCess", "LIA009", "Output GST Cess", "Duties & Taxes", AccountNature.Credit));
                else
                    required.Add(("InputCess", "AST010", "Input GST Cess", "Current Assets", AccountNature.Debit));
            }

            if (invoice.IsReverseCharge && !isSalesSide && invoice.TaxAmount > 0m)
            {
                required.Add(("InputGstRcm", "AST011", "Input GST (RCM)", "Current Assets", AccountNature.Debit));
                required.Add(("OutputGstRcmPayable", "LIA010", "Output GST RCM Payable", "Duties & Taxes", AccountNature.Credit));
            }

            if (required.Count == 0) return;

            var existingAccounts = await _context.Accounts
                .Where(a => a.CompanyId == companyId && a.IsActive)
                .ToListAsync();

            bool addedAny = false;
            foreach (var spec in required)
            {
                var acc = existingAccounts.FirstOrDefault(a =>
                    string.Equals(a.AccountName, spec.name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a.AccountCode, spec.code, StringComparison.OrdinalIgnoreCase));

                if (acc == null)
                {
                    acc = new Account
                    {
                        CompanyId = companyId,
                        AccountCode = spec.code,
                        AccountName = spec.name,
                        AccountGroup = spec.group,
                        Nature = spec.nature,
                        IsSystem = false,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    };
                    _context.Accounts.Add(acc);
                    existingAccounts.Add(acc);
                    addedAny = true;
                }

                specialAccounts[spec.key] = acc;
            }

            if (addedAny)
            {
                await _context.SaveChangesAsync();
            }
        }

        internal static string NormalizeStateCode(string? stateCode, string? gstin)
        {
            var sc = (stateCode ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(sc))
            {
                if (sc.Length >= 2 && char.IsDigit(sc[0]) && char.IsDigit(sc[1]))
                    return sc.Substring(0, 2);
                return sc.ToUpperInvariant();
            }

            var g = (gstin ?? string.Empty).Trim();
            if (g.Length >= 2 && char.IsDigit(g[0]) && char.IsDigit(g[1]))
                return g.Substring(0, 2);

            return string.Empty;
        }

        private Invoice BuildInvoiceEntityAsync(InvoiceCreateDto dto, Company company, int fyId, string invoiceNo, string username, Dictionary<int, Product> products, Party party)
        {
            decimal calcGross = 0, calcDiscount = 0, calcCGST = 0, calcSGST = 0, calcIGST = 0, calcCess = 0, calcTax = 0, calcNet = 0;
            bool isSalesSide = dto.InvoiceType == "Sales" || dto.InvoiceType == "SalesReturn";
            bool isExportLut = dto.IsExportLut && isSalesSide;
            bool isRcmPurchase = dto.IsReverseCharge && (dto.InvoiceType == "Purchase" || dto.InvoiceType == "PurchaseReturn");

            var companyState = NormalizeStateCode(company.StateCode, company.GSTNo);
            var partyState = NormalizeStateCode(party.StateCode, party.GSTIN);
            var posState = NormalizeStateCode(dto.PlaceOfSupply, null);
            var supplyState = !string.IsNullOrEmpty(posState) ? posState : partyState;
            bool isIntraState = !isExportLut &&
                                (string.IsNullOrEmpty(companyState) || string.IsNullOrEmpty(supplyState) ||
                                 string.Equals(companyState, supplyState, StringComparison.OrdinalIgnoreCase));

            var invoiceItems = new List<InvoiceItem>();

            foreach (var item in dto.Items)
            {
                var product = products[item.ProductId];
                decimal totalStockQty = item.Quantity + item.FreeQuantity;
                bool skipStockCheck = dto.InvoiceType == "Sales" && dto.AllowNegativeStock;
                if ((dto.InvoiceType == "Sales" || dto.InvoiceType == "PurchaseReturn") && product.IsStockItem && !skipStockCheck && product.CurrentStock < totalStockQty)
                    throw new InvalidOperationException($"Insufficient stock for {product.ProductName}. Available: {product.CurrentStock}");

                decimal itemGross = Math.Round(item.Quantity * item.Rate, 2, MidpointRounding.AwayFromZero);
                decimal itemDiscount = Math.Round(item.Discount, 2, MidpointRounding.AwayFromZero);
                decimal netLineBase = itemGross - itemDiscount;
                if (netLineBase < 0) throw new ArgumentException($"Discount cannot be greater than Gross Amount for Product ID {item.ProductId}.");

                decimal effectiveGstPercent = isExportLut ? 0m : item.GSTPercent;
                decimal effectiveCessPercent = isExportLut ? 0m : item.CessPercent;

                decimal taxableAmount = netLineBase;
                decimal cgst = 0, sgst = 0, igst = 0, cess = 0;

                if (effectiveGstPercent > 0 || effectiveCessPercent > 0)
                {
                    if (dto.IsTaxInclusive)
                    {
                        decimal combinedRate = effectiveGstPercent + effectiveCessPercent;
                        taxableAmount = Math.Round(netLineBase * 100m / (100m + combinedRate), 2, MidpointRounding.AwayFromZero);
                        decimal totalCombinedTax = netLineBase - taxableAmount;

                        if (effectiveCessPercent > 0 && effectiveGstPercent > 0)
                        {
                            decimal rawCess = Math.Round(taxableAmount * (effectiveCessPercent / 100m), 2, MidpointRounding.AwayFromZero);
                            cess = Math.Min(totalCombinedTax, rawCess);
                            decimal totalGst = totalCombinedTax - cess;
                            if (isIntraState)
                            {
                                decimal halfTax = Math.Round(totalGst / 2m, 2, MidpointRounding.AwayFromZero);
                                cgst = halfTax;
                                sgst = halfTax;
                                taxableAmount = netLineBase - (cgst + sgst + cess);
                            }
                            else
                            {
                                igst = totalGst;
                            }
                        }
                        else if (effectiveCessPercent > 0)
                        {
                            cess = totalCombinedTax;
                        }
                        else
                        {
                            if (isIntraState)
                            {
                                decimal halfTax = Math.Round(totalCombinedTax / 2m, 2, MidpointRounding.AwayFromZero);
                                cgst = halfTax;
                                sgst = halfTax;
                                taxableAmount = netLineBase - (cgst + sgst + cess);
                            }
                            else
                            {
                                igst = totalCombinedTax;
                            }
                        }
                    }
                    else
                    {
                        if (effectiveGstPercent > 0)
                        {
                            if (isIntraState)
                            {
                                cgst = Math.Round(taxableAmount * (effectiveGstPercent / 200m), 2, MidpointRounding.AwayFromZero);
                                sgst = Math.Round(taxableAmount * (effectiveGstPercent / 200m), 2, MidpointRounding.AwayFromZero);
                            }
                            else
                            {
                                igst = Math.Round(taxableAmount * (effectiveGstPercent / 100m), 2, MidpointRounding.AwayFromZero);
                            }
                        }

                        if (effectiveCessPercent > 0)
                        {
                            cess = Math.Round(taxableAmount * (effectiveCessPercent / 100m), 2, MidpointRounding.AwayFromZero);
                        }
                    }
                }

                decimal itemTax = cgst + sgst + igst + cess;
                decimal itemNet = isRcmPurchase ? taxableAmount : (taxableAmount + itemTax);

                if (item.Amount != 0 &&
                    Math.Abs(itemNet - item.Amount) > 0.05m &&
                    !(isRcmPurchase && Math.Abs((taxableAmount + itemTax) - item.Amount) <= 0.05m))
                {
                    throw new ArgumentException($"Item net amount mismatch for Product ID {item.ProductId}. Expected: {itemNet}, Provided: {item.Amount}");
                }

                calcGross += taxableAmount + itemDiscount;
                calcDiscount += itemDiscount;
                calcCGST += cgst;
                calcSGST += sgst;
                calcIGST += igst;
                calcCess += cess;
                calcTax += itemTax;
                calcNet += itemNet;

                invoiceItems.Add(new InvoiceItem
                {
                    ProductId = item.ProductId,
                    OriginalInvoiceItemId = item.OriginalInvoiceItemId,
                    IsPriceOverridden = item.IsPriceOverridden,
                    OverrideReason = item.OverrideReason ?? "",
                    Quantity = item.Quantity,
                    FreeQuantity = item.FreeQuantity,
                    Rate = item.Rate,
                    Discount = itemDiscount,
                    GSTPercent = effectiveGstPercent,
                    CessPercent = effectiveCessPercent,
                    CessAmount = cess,
                    TaxableAmount = taxableAmount,
                    CGSTAmount = cgst,
                    SGSTAmount = sgst,
                    IGSTAmount = igst,
                    ItcEligibility = item.ItcEligibility,
                    BatchNo = item.BatchNo,
                    MfgDate = item.MfgDate.HasValue ? DateTime.SpecifyKind(item.MfgDate.Value, DateTimeKind.Utc) : null,
                    ExpiryDate = item.ExpiryDate.HasValue ? DateTime.SpecifyKind(item.ExpiryDate.Value, DateTimeKind.Utc) : null,
                    Amount = itemNet
                });
            }

            decimal additionalChargesTotal = 0m;
            var invoiceCharges = new List<InvoiceCharge>();
            if (dto.AdditionalCharges != null)
            {
                foreach (var chargeDto in dto.AdditionalCharges)
                {
                    decimal amt = Math.Round(chargeDto.Amount, 2, MidpointRounding.AwayFromZero);
                    if (amt == 0m) continue;
                    string cType = NormalizeChargeType(chargeDto.ChargeType);
                    string cName = string.IsNullOrWhiteSpace(chargeDto.ChargeName) ? cType : chargeDto.ChargeName.Trim();

                    decimal cCgst = 0m, cSgst = 0m, cIgst = 0m;
                    if (!isExportLut && chargeDto.GSTPercent > 0)
                    {
                        if (isIntraState)
                        {
                            cCgst = Math.Round(amt * (chargeDto.GSTPercent / 200m), 2, MidpointRounding.AwayFromZero);
                            cSgst = Math.Round(amt * (chargeDto.GSTPercent / 200m), 2, MidpointRounding.AwayFromZero);
                        }
                        else
                        {
                            cIgst = Math.Round(amt * (chargeDto.GSTPercent / 100m), 2, MidpointRounding.AwayFromZero);
                        }
                    }

                    decimal cTax = cCgst + cSgst + cIgst;
                    additionalChargesTotal += amt;
                    calcCGST += cCgst;
                    calcSGST += cSgst;
                    calcIGST += cIgst;
                    calcTax += cTax;
                    calcNet += isRcmPurchase ? amt : (amt + cTax);

                    invoiceCharges.Add(new InvoiceCharge
                    {
                        CompanyId = company.Id,
                        ChargeName = cName,
                        ChargeType = cType,
                        Amount = amt,
                        GSTPercent = isExportLut ? 0m : chargeDto.GSTPercent,
                        TaxAmount = cTax
                    });
                }
            }

            decimal roundedNet = Math.Round(calcNet, 0, MidpointRounding.AwayFromZero);
            return new Invoice
            {
                CompanyId = company.Id,
                FinancialYearId = fyId,
                PartyId = dto.PartyId,
                InvoiceType = dto.InvoiceType,
                InvoiceNo = invoiceNo,
                DocumentNo = string.IsNullOrWhiteSpace(dto.DocumentNo) ? null : dto.DocumentNo.Trim(),
                InvoiceDate = dto.InvoiceDate,
                PlaceOfSupply = !string.IsNullOrWhiteSpace(dto.PlaceOfSupply)
                    ? dto.PlaceOfSupply.Trim()
                    : (!string.IsNullOrEmpty(supplyState) ? supplyState : string.Empty),
                OriginalInvoiceId = dto.OriginalInvoiceId,
                IsTaxInclusive = dto.IsTaxInclusive,
                IsReverseCharge = dto.IsReverseCharge,
                IsExportLut = isExportLut,
                LutNumber = isExportLut ? dto.LutNumber?.Trim() : dto.LutNumber?.Trim(),
                AdditionalChargesTotal = additionalChargesTotal,
                GrossAmount = calcGross,
                DiscountAmount = calcDiscount,
                CGSTAmount = calcCGST,
                SGSTAmount = calcSGST,
                IGSTAmount = calcIGST,
                CessAmount = calcCess,
                TaxAmount = calcTax,
                NetAmount = roundedNet,
                Remarks = dto.Remarks,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = username,
                Items = invoiceItems,
                AdditionalCharges = invoiceCharges
            };
        }

        private async Task ValidateSalesReturnItemsAsync(InvoiceCreateDto dto, int companyId, int? excludeInvoiceId = null)
        {
            if (dto.OriginalInvoiceId == null)
                throw new ValidationException("OriginalInvoiceId is required for Sales Return.");

            var origInvoice = await _context.Invoices
                .FirstOrDefaultAsync(i => i.Id == dto.OriginalInvoiceId && i.CompanyId == companyId && i.InvoiceType == "Sales");
            if (origInvoice == null)
                throw new ValidationException("Invalid original sales invoice.");
            if (origInvoice.IsCancelled)
                throw new ValidationException("Cannot create Sales Return against a cancelled original sales invoice.");

            var pendingReturnByOrigItem = new Dictionary<int, decimal>();

            foreach (var item in dto.Items)
            {
                if (item.OriginalInvoiceItemId == null)
                    throw new ValidationException("OriginalInvoiceItemId is required for Sales Return items.");

                var origItem = await _context.InvoiceItems
                    .FirstOrDefaultAsync(i => i.Id == item.OriginalInvoiceItemId && i.InvoiceId == dto.OriginalInvoiceId && i.CompanyId == companyId);
                if (origItem == null)
                    throw new ValidationException("Original InvoiceItem not found or does not belong to the original invoice.");

                if (item.ProductId != origItem.ProductId)
                    throw new ValidationException($"Return item ProductId {item.ProductId} does not match original invoice item ProductId {origItem.ProductId}.");

                decimal newQty = item.Quantity + item.FreeQuantity;
                decimal alreadyReturnedQty = await _context.InvoiceItems
                    .Where(i => i.CompanyId == companyId &&
                                i.OriginalInvoiceItemId == item.OriginalInvoiceItemId &&
                                !i.Invoice!.IsCancelled &&
                                (!excludeInvoiceId.HasValue || i.InvoiceId != excludeInvoiceId.Value))
                    .SumAsync(i => i.Quantity + i.FreeQuantity);

                pendingReturnByOrigItem.TryGetValue(origItem.Id, out decimal pendingQty);
                decimal origQty = origItem.Quantity + origItem.FreeQuantity;
                if (alreadyReturnedQty + pendingQty + newQty > origQty)
                    throw new InvalidOperationException("Return quantity exceeds original sold quantity.");
                pendingReturnByOrigItem[origItem.Id] = pendingQty + newQty;

                item.Rate = origItem.Rate;
                item.GSTPercent = origItem.GSTPercent;
                if (item.Discount > origItem.Discount)
                    throw new ValidationException("Return discount cannot exceed original discount.");
            }
        }

        private async Task ValidatePurchaseReturnItemsAsync(
            InvoiceCreateDto dto,
            int companyId,
            Dictionary<int, Product> products,
            int? excludeInvoiceId = null)
        {
            if (dto.OriginalInvoiceId.HasValue)
            {
                var origInvoice = await _context.Invoices
                    .FirstOrDefaultAsync(i => i.Id == dto.OriginalInvoiceId.Value && i.CompanyId == companyId && i.InvoiceType == "Purchase");
                if (origInvoice == null)
                    throw new ValidationException("Invalid original purchase invoice.");
                if (origInvoice.IsCancelled)
                    throw new ValidationException("Cannot create Purchase Return against a cancelled original purchase invoice.");
            }

            var pendingReturnByOrigItem = new Dictionary<int, decimal>();

            foreach (var item in dto.Items)
            {
                if (!item.OriginalInvoiceItemId.HasValue)
                    continue;

                var origItem = await _context.InvoiceItems
                    .Include(i => i.Invoice)
                    .FirstOrDefaultAsync(i => i.Id == item.OriginalInvoiceItemId.Value && i.CompanyId == companyId);
                if (origItem == null)
                    throw new InvalidOperationException("Original purchase item not found.");

                if (origItem.Invoice != null)
                {
                    if (origItem.Invoice.InvoiceType != "Purchase")
                        throw new ValidationException("Original InvoiceItem does not belong to a Purchase invoice.");
                    if (origItem.Invoice.IsCancelled)
                        throw new ValidationException("Cannot create Purchase Return against a cancelled original purchase invoice.");
                }

                if (dto.OriginalInvoiceId.HasValue && origItem.InvoiceId != dto.OriginalInvoiceId.Value)
                    throw new ValidationException("Original InvoiceItem does not belong to the original invoice.");

                if (item.ProductId != origItem.ProductId)
                    throw new ValidationException($"Return item ProductId {item.ProductId} does not match original purchase item ProductId {origItem.ProductId}.");

                // Stock items enforce returnable layer qty via UpdateInventoryAndFifoAsync;
                // non-stock items must still be capped at original purchased quantity here.
                if (products.TryGetValue(item.ProductId, out var product) && !product.IsStockItem)
                {
                    decimal newQty = item.Quantity + item.FreeQuantity;
                    decimal alreadyReturnedQty = await _context.InvoiceItems
                        .Where(i => i.CompanyId == companyId &&
                                    i.OriginalInvoiceItemId == item.OriginalInvoiceItemId.Value &&
                                    !i.Invoice!.IsCancelled &&
                                    (!excludeInvoiceId.HasValue || i.InvoiceId != excludeInvoiceId.Value))
                        .SumAsync(i => i.Quantity + i.FreeQuantity);

                    pendingReturnByOrigItem.TryGetValue(origItem.Id, out decimal pendingQty);
                    decimal origQty = origItem.Quantity + origItem.FreeQuantity;
                    if (alreadyReturnedQty + pendingQty + newQty > origQty)
                        throw new ValidationException("Return quantity exceeds original purchased quantity.");
                    pendingReturnByOrigItem[origItem.Id] = pendingQty + newQty;
                }
            }
        }

        private Journal CreateJournal(InvoiceCreateDto dto, int companyId, int fyId, Invoice invoice, Party party, Dictionary<string, Account?> accounts, Dictionary<string, Account> sundryAccounts, string username, string generatedInvoiceNo, decimal totalCOGS, Dictionary<int, Product> products)
        {
            var journal = new Journal
            {
                CompanyId = companyId,
                FinancialYearId = fyId,
                VoucherDate = dto.InvoiceDate,
                VoucherType = dto.InvoiceType,
                VoucherNo = generatedInvoiceNo,
                Narration = $"Auto-generated for {dto.InvoiceType} Invoice #{generatedInvoiceNo}",
                IsAutoGenerated = true,
                Status = JournalStatus.Posted,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = username,
                Lines = new List<JournalLine>()
            };

            decimal baseAmount = invoice.Items?.Sum(it => it.TaxableAmount) ?? (invoice.GrossAmount - invoice.DiscountAmount);
            decimal chargesTotal = invoice.AdditionalChargesTotal;
            decimal chargeCGST = invoice.CGSTAmount - (invoice.Items?.Sum(it => it.CGSTAmount) ?? 0m);
            decimal chargeSGST = invoice.SGSTAmount - (invoice.Items?.Sum(it => it.SGSTAmount) ?? 0m);
            decimal chargeIGST = invoice.IGSTAmount - (invoice.Items?.Sum(it => it.IGSTAmount) ?? 0m);

            bool isCashSettlement =
                string.Equals(dto.SettlementMode?.Trim(), "Cash", StringComparison.OrdinalIgnoreCase) ||
                (string.IsNullOrWhiteSpace(dto.SettlementMode) &&
                 (string.Equals(dto.Remarks?.Trim(), "Cash", StringComparison.OrdinalIgnoreCase) ||
                  (dto.Remarks?.TrimStart().StartsWith("Cash |", StringComparison.OrdinalIgnoreCase) ?? false)));

            if (dto.InvoiceType == "Sales")
            {
                int settlementAccountId = party.AccountId;
                if (isCashSettlement)
                {
                    var cashAcc = accounts["Cash"]
                        ?? throw new ValidationException("Cash account (AST001) is not configured for Cash settlement.");
                    settlementAccountId = cashAcc.Id;
                }
                journal.Lines.Add(new JournalLine { AccountId = settlementAccountId, Debit = invoice.NetAmount, Credit = 0, InvoiceId = invoice.Id });
                journal.Lines.Add(new JournalLine { AccountId = accounts["Sales"]!.Id, Debit = 0, Credit = baseAmount });

                if (invoice.AdditionalCharges != null)
                {
                    foreach (var charge in invoice.AdditionalCharges)
                    {
                        if (charge.Amount == 0m) continue;
                        var acc = sundryAccounts[NormalizeChargeType(charge.ChargeType)];
                        if (charge.Amount > 0m)
                            journal.Lines.Add(new JournalLine { AccountId = acc.Id, Debit = 0, Credit = charge.Amount });
                        else
                            journal.Lines.Add(new JournalLine { AccountId = acc.Id, Debit = -charge.Amount, Credit = 0 });
                    }
                }

                if (invoice.CGSTAmount > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["OutputCGST"]!.Id, Debit = 0, Credit = invoice.CGSTAmount });
                if (invoice.SGSTAmount > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["OutputSGST"]!.Id, Debit = 0, Credit = invoice.SGSTAmount });
                if (invoice.IGSTAmount > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["OutputIGST"]!.Id, Debit = 0, Credit = invoice.IGSTAmount });
                if (invoice.CessAmount > 0) journal.Lines.Add(new JournalLine { AccountId = sundryAccounts["OutputCess"].Id, Debit = 0, Credit = invoice.CessAmount });

                decimal exactNet = baseAmount + chargesTotal + invoice.CGSTAmount + invoice.SGSTAmount + invoice.IGSTAmount + invoice.CessAmount;
                decimal roundOff = invoice.NetAmount - exactNet;
                if (roundOff > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["RoundOff"]!.Id, Debit = 0, Credit = roundOff });
                else if (roundOff < 0) journal.Lines.Add(new JournalLine { AccountId = accounts["RoundOff"]!.Id, Debit = -roundOff, Credit = 0 });

                if (totalCOGS > 0)
                {
                    journal.Lines.Add(new JournalLine { AccountId = accounts["COGS"]!.Id, Debit = totalCOGS, Credit = 0 });
                    journal.Lines.Add(new JournalLine { AccountId = accounts["Inventory"]!.Id, Debit = 0, Credit = totalCOGS });
                }
            }
            else if (dto.InvoiceType == "Purchase")
            {
                decimal stockAmount = 0;
                decimal nonStockAmount = 0;
                decimal eligibleCGST = invoice.IsReverseCharge ? 0m : chargeCGST;
                decimal eligibleSGST = invoice.IsReverseCharge ? 0m : chargeSGST;
                decimal eligibleIGST = invoice.IsReverseCharge ? 0m : chargeIGST;
                decimal eligibleCess = 0m;
                decimal rcmTotalTax = invoice.IsReverseCharge ? (invoice.CGSTAmount + invoice.SGSTAmount + invoice.IGSTAmount + invoice.CessAmount) : 0m;
                foreach (var item in invoice.Items!)
                {
                    var p = products[item.ProductId];
                    decimal itemBase = item.TaxableAmount;
                    if (!invoice.IsReverseCharge)
                    {
                        if (item.ItcEligibility == CheckBook.Domain.Taxation.ItcEligibility.Ineligible)
                        {
                            itemBase += item.CGSTAmount + item.SGSTAmount + item.IGSTAmount + item.CessAmount;
                        }
                        else
                        {
                            eligibleCGST += item.CGSTAmount;
                            eligibleSGST += item.SGSTAmount;
                            eligibleIGST += item.IGSTAmount;
                            eligibleCess += item.CessAmount;
                        }
                    }
                    if (p.IsStockItem) stockAmount += itemBase;
                    else nonStockAmount += itemBase;
                }

                if (stockAmount > 0)
                    journal.Lines.Add(new JournalLine { AccountId = accounts["Inventory"]!.Id, Debit = stockAmount, Credit = 0 });

                if (nonStockAmount > 0)
                    journal.Lines.Add(new JournalLine { AccountId = accounts["Purchase"]!.Id, Debit = nonStockAmount, Credit = 0 });

                if (invoice.AdditionalCharges != null)
                {
                    foreach (var charge in invoice.AdditionalCharges)
                    {
                        if (charge.Amount == 0m) continue;
                        var acc = sundryAccounts[NormalizeChargeType(charge.ChargeType)];
                        if (charge.Amount > 0m)
                            journal.Lines.Add(new JournalLine { AccountId = acc.Id, Debit = charge.Amount, Credit = 0 });
                        else
                            journal.Lines.Add(new JournalLine { AccountId = acc.Id, Debit = 0, Credit = -charge.Amount });
                    }
                }

                if (invoice.IsReverseCharge)
                {
                    if (rcmTotalTax > 0m)
                    {
                        journal.Lines.Add(new JournalLine { AccountId = sundryAccounts["InputGstRcm"].Id, Debit = rcmTotalTax, Credit = 0 });
                        journal.Lines.Add(new JournalLine { AccountId = sundryAccounts["OutputGstRcmPayable"].Id, Debit = 0, Credit = rcmTotalTax });
                    }
                }
                else
                {
                    if (eligibleCGST > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["InputCGST"]!.Id, Debit = eligibleCGST, Credit = 0 });
                    if (eligibleSGST > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["InputSGST"]!.Id, Debit = eligibleSGST, Credit = 0 });
                    if (eligibleIGST > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["InputIGST"]!.Id, Debit = eligibleIGST, Credit = 0 });
                    if (eligibleCess > 0) journal.Lines.Add(new JournalLine { AccountId = sundryAccounts["InputCess"].Id, Debit = eligibleCess, Credit = 0 });
                }

                decimal exactNet = invoice.IsReverseCharge
                    ? (nonStockAmount + stockAmount + chargesTotal)
                    : (nonStockAmount + stockAmount + chargesTotal + eligibleCGST + eligibleSGST + eligibleIGST + eligibleCess);
                decimal roundOff = invoice.NetAmount - exactNet;

                if (roundOff > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["RoundOff"]!.Id, Debit = roundOff, Credit = 0 });
                else if (roundOff < 0) journal.Lines.Add(new JournalLine { AccountId = accounts["RoundOff"]!.Id, Debit = 0, Credit = -roundOff });

                int purchaseSettlementAccountId = party.AccountId;
                if (isCashSettlement)
                {
                    var cashAcc = accounts["Cash"]
                        ?? throw new ValidationException("Cash account (AST001) is not configured for Cash settlement.");
                    purchaseSettlementAccountId = cashAcc.Id;
                }
                journal.Lines.Add(new JournalLine { AccountId = purchaseSettlementAccountId, Debit = 0, Credit = invoice.NetAmount, InvoiceId = invoice.Id });
            }
            else if (dto.InvoiceType == "SalesReturn")
            {
                journal.Lines.Add(new JournalLine { AccountId = accounts["SalesReturn"]!.Id, Debit = baseAmount, Credit = 0 });

                if (invoice.AdditionalCharges != null)
                {
                    foreach (var charge in invoice.AdditionalCharges)
                    {
                        if (charge.Amount == 0m) continue;
                        var acc = sundryAccounts[NormalizeChargeType(charge.ChargeType)];
                        if (charge.Amount > 0m)
                            journal.Lines.Add(new JournalLine { AccountId = acc.Id, Debit = charge.Amount, Credit = 0 });
                        else
                            journal.Lines.Add(new JournalLine { AccountId = acc.Id, Debit = 0, Credit = -charge.Amount });
                    }
                }

                if (invoice.CGSTAmount > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["OutputCGST"]!.Id, Debit = invoice.CGSTAmount, Credit = 0 });
                if (invoice.SGSTAmount > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["OutputSGST"]!.Id, Debit = invoice.SGSTAmount, Credit = 0 });
                if (invoice.IGSTAmount > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["OutputIGST"]!.Id, Debit = invoice.IGSTAmount, Credit = 0 });
                if (invoice.CessAmount > 0) journal.Lines.Add(new JournalLine { AccountId = sundryAccounts["OutputCess"].Id, Debit = invoice.CessAmount, Credit = 0 });

                decimal exactNet = baseAmount + chargesTotal + invoice.CGSTAmount + invoice.SGSTAmount + invoice.IGSTAmount + invoice.CessAmount;
                decimal roundOff = invoice.NetAmount - exactNet;
                if (roundOff > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["RoundOff"]!.Id, Debit = roundOff, Credit = 0 });
                else if (roundOff < 0) journal.Lines.Add(new JournalLine { AccountId = accounts["RoundOff"]!.Id, Debit = 0, Credit = -roundOff });

                journal.Lines.Add(new JournalLine { AccountId = party.AccountId, Debit = 0, Credit = invoice.NetAmount, InvoiceId = invoice.Id });

                if (totalCOGS > 0)
                {
                    journal.Lines.Add(new JournalLine { AccountId = accounts["Inventory"]!.Id, Debit = totalCOGS, Credit = 0 });
                    journal.Lines.Add(new JournalLine { AccountId = accounts["COGS"]!.Id, Debit = 0, Credit = totalCOGS });
                }
            }
            else if (dto.InvoiceType == "PurchaseReturn")
            {
                decimal stockAmount = 0;
                decimal nonStockAmount = 0;
                decimal eligibleCGST = invoice.IsReverseCharge ? 0m : chargeCGST;
                decimal eligibleSGST = invoice.IsReverseCharge ? 0m : chargeSGST;
                decimal eligibleIGST = invoice.IsReverseCharge ? 0m : chargeIGST;
                decimal eligibleCess = 0m;
                decimal rcmTotalTax = invoice.IsReverseCharge ? (invoice.CGSTAmount + invoice.SGSTAmount + invoice.IGSTAmount + invoice.CessAmount) : 0m;

                foreach (var item in invoice.Items!)
                {
                    var p = products[item.ProductId];
                    decimal itemBase = item.TaxableAmount;

                    if (!invoice.IsReverseCharge)
                    {
                        if (item.ItcEligibility == CheckBook.Domain.Taxation.ItcEligibility.Ineligible)
                        {
                            itemBase += item.CGSTAmount + item.SGSTAmount + item.IGSTAmount + item.CessAmount;
                        }
                        else
                        {
                            eligibleCGST += item.CGSTAmount;
                            eligibleSGST += item.SGSTAmount;
                            eligibleIGST += item.IGSTAmount;
                            eligibleCess += item.CessAmount;
                        }
                    }

                    if (p.IsStockItem) stockAmount += itemBase;
                    else nonStockAmount += itemBase;
                }

                journal.Lines.Add(new JournalLine { AccountId = party.AccountId, Debit = invoice.NetAmount, Credit = 0, InvoiceId = invoice.Id });

                if (totalCOGS > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["Inventory"]!.Id, Debit = 0, Credit = totalCOGS });

                decimal inventoryVariance = stockAmount - totalCOGS;
                decimal finalPurchaseReturnCredit = nonStockAmount + inventoryVariance;

                if (finalPurchaseReturnCredit > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["PurchaseReturn"]!.Id, Debit = 0, Credit = finalPurchaseReturnCredit });
                else if (finalPurchaseReturnCredit < 0) journal.Lines.Add(new JournalLine { AccountId = accounts["PurchaseReturn"]!.Id, Debit = -finalPurchaseReturnCredit, Credit = 0 });

                if (invoice.AdditionalCharges != null)
                {
                    foreach (var charge in invoice.AdditionalCharges)
                    {
                        if (charge.Amount == 0m) continue;
                        var acc = sundryAccounts[NormalizeChargeType(charge.ChargeType)];
                        if (charge.Amount > 0m)
                            journal.Lines.Add(new JournalLine { AccountId = acc.Id, Debit = 0, Credit = charge.Amount });
                        else
                            journal.Lines.Add(new JournalLine { AccountId = acc.Id, Debit = -charge.Amount, Credit = 0 });
                    }
                }

                if (invoice.IsReverseCharge)
                {
                    if (rcmTotalTax > 0m)
                    {
                        journal.Lines.Add(new JournalLine { AccountId = sundryAccounts["OutputGstRcmPayable"].Id, Debit = rcmTotalTax, Credit = 0 });
                        journal.Lines.Add(new JournalLine { AccountId = sundryAccounts["InputGstRcm"].Id, Debit = 0, Credit = rcmTotalTax });
                    }
                }
                else
                {
                    if (eligibleCGST > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["InputCGST"]!.Id, Debit = 0, Credit = eligibleCGST });
                    if (eligibleSGST > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["InputSGST"]!.Id, Debit = 0, Credit = eligibleSGST });
                    if (eligibleIGST > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["InputIGST"]!.Id, Debit = 0, Credit = eligibleIGST });
                    if (eligibleCess > 0) journal.Lines.Add(new JournalLine { AccountId = sundryAccounts["InputCess"].Id, Debit = 0, Credit = eligibleCess });
                }

                decimal exactNet = invoice.IsReverseCharge
                    ? (nonStockAmount + stockAmount + chargesTotal)
                    : (nonStockAmount + stockAmount + chargesTotal + eligibleCGST + eligibleSGST + eligibleIGST + eligibleCess);
                decimal roundOff = invoice.NetAmount - exactNet;

                if (roundOff > 0) journal.Lines.Add(new JournalLine { AccountId = accounts["RoundOff"]!.Id, Debit = 0, Credit = roundOff });
                else if (roundOff < 0) journal.Lines.Add(new JournalLine { AccountId = accounts["RoundOff"]!.Id, Debit = -roundOff, Credit = 0 });
            }

            if (journal.Lines.Sum(x => x.Debit) != journal.Lines.Sum(x => x.Credit))
                throw new InvalidOperationException($"Generated Journal is not balanced. Debits: {journal.Lines.Sum(x => x.Debit)}, Credits: {journal.Lines.Sum(x => x.Credit)}");

            return journal;
        }

        private async Task ReverseJournalAsync(Invoice invoice, int companyId, string username)
        {
            if (invoice.Journal == null || invoice.Journal.Lines == null || invoice.Journal.Lines.Count == 0) return;

            var fy = await _context.FinancialYears.FindAsync(invoice.FinancialYearId);
            string fyShort = fy != null ? fy.YearName : "XX-XX";

            string revVoucherNo = await _sequenceService.GetNextDocumentNumberAsync(companyId, invoice.FinancialYearId, DocumentTypes.Journal, fyShort);

            var reverseJournal = new Journal
            {
                CompanyId = invoice.CompanyId,
                FinancialYearId = invoice.FinancialYearId,
                VoucherDate = invoice.InvoiceDate,
                VoucherType = DocumentTypes.Journal,
                VoucherNo = revVoucherNo,
                Narration = $"Reversal of Cancelled {invoice.InvoiceType} Invoice #{invoice.InvoiceNo}",
                IsReversal = true,
                IsAutoGenerated = true,
                Status = JournalStatus.Posted,
                ReversedJournalId = invoice.JournalId,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = username,
                Lines = invoice.Journal.Lines.Select(line => new JournalLine
                {
                    AccountId = line.AccountId,
                    Debit = line.Credit,
                    Credit = line.Debit
                }).ToList()
            };

            invoice.Journal.Status = JournalStatus.Reversed;

            if (reverseJournal.Lines.Sum(x => x.Debit) != reverseJournal.Lines.Sum(x => x.Credit))
                throw new InvalidOperationException("Reversal Journal is not balanced.");

            _context.Journals.Add(reverseJournal);
        }
    }
}
