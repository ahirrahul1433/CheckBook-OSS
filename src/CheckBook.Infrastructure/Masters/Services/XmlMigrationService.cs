using CheckBook.Application.GST.Constants;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Audit;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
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
using System.Xml;
using System.Xml.Linq;

namespace CheckBook.Infrastructure.Masters.Services
{
    public class XmlMigrationService(ApplicationDbContext context) : IXmlMigrationService
    {
        private readonly ApplicationDbContext _context = context;

        private static readonly Regex GstinRegex = new(
            @"^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$",
            RegexOptions.Compiled);

        public async Task<XmlMigrationPreviewDto> ParseXmlAsync(
            int companyId,
            XmlMigrationRequestDto request,
            CancellationToken ct = default)
        {
            string xml = ExtractXmlText(request);
            var parsed = ParseXDocumentSafely(xml);

            var existingGroups = (await _context.AccountGroups
                .AsNoTracking()
                .Where(g => g.CompanyId == companyId && g.IsActive)
                .Select(g => g.GroupName)
                .ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var existingParties = (await _context.Parties
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .Select(p => p.PartyName)
                .ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var existingAccounts = (await _context.Accounts
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId && a.IsActive)
                .Select(a => a.AccountName)
                .ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var existingProducts = (await _context.Products
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .Select(p => p.ProductName)
                .ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var g in parsed.Groups)
                g.IsDuplicate = existingGroups.Contains(g.Name);

            foreach (var l in parsed.Ledgers)
            {
                l.IsDuplicate = l.Classification == "Party"
                    ? (existingParties.Contains(l.Name) || existingAccounts.Contains(l.Name))
                    : existingAccounts.Contains(l.Name);
            }

            foreach (var s in parsed.StockItems)
                s.IsDuplicate = existingProducts.Contains(s.Name);

            parsed.FileName = string.IsNullOrWhiteSpace(request.FileName) ? "Master.xml" : request.FileName.Trim();
            parsed.GroupCount = parsed.Groups.Count;
            parsed.PartyCount = parsed.Ledgers.Count(l => l.Classification == "Party");
            parsed.AccountCount = parsed.Ledgers.Count(l => l.Classification != "Party");
            parsed.ProductCount = parsed.StockItems.Count;
            parsed.DuplicateGroups = parsed.Groups.Count(g => g.IsDuplicate);
            parsed.DuplicateParties = parsed.Ledgers.Count(l => l.Classification == "Party" && l.IsDuplicate);
            parsed.DuplicateAccounts = parsed.Ledgers.Count(l => l.Classification != "Party" && l.IsDuplicate);
            parsed.DuplicateProducts = parsed.StockItems.Count(s => s.IsDuplicate);

            return parsed;
        }

        public async Task<XmlMigrationCommitResultDto> CommitXmlAsync(
            int companyId,
            string username,
            XmlMigrationRequestDto request,
            CancellationToken ct = default)
        {
            var preview = request.EditedPreview ?? await ParseXmlAsync(companyId, request, ct);
            preview.Groups ??= new List<XmlGroupPreviewDto>();
            preview.Ledgers ??= new List<XmlLedgerPreviewDto>();
            preview.StockItems ??= new List<XmlStockItemPreviewDto>();
            preview.Warnings ??= new List<string>();
            if (string.IsNullOrWhiteSpace(preview.FileName) && !string.IsNullOrWhiteSpace(request.FileName))
                preview.FileName = request.FileName;

            ValidatePreview(preview);

            var ownsTransaction = _context.Database.CurrentTransaction == null && _context.Database.IsRelational();
            await using var transaction = ownsTransaction ? await _context.Database.BeginTransactionAsync(ct) : null;
            try
            {
                var existingGroups = await _context.AccountGroups
                    .Where(g => g.CompanyId == companyId && g.IsActive)
                    .Select(g => g.GroupName)
                    .ToListAsync(ct);
                var groupSet = new HashSet<string>(existingGroups, StringComparer.OrdinalIgnoreCase);

                var existingAccountNames = await _context.Accounts
                    .Where(a => a.CompanyId == companyId && a.IsActive)
                    .Select(a => a.AccountName)
                    .ToListAsync(ct);
                var accountNameSet = new HashSet<string>(existingAccountNames, StringComparer.OrdinalIgnoreCase);

                var existingAccountCodes = await _context.Accounts
                    .IgnoreQueryFilters()
                    .Where(a => a.CompanyId == companyId)
                    .Select(a => a.AccountCode)
                    .ToListAsync(ct);
                var accountCodeSet = new HashSet<string>(existingAccountCodes, StringComparer.OrdinalIgnoreCase);

                var existingParties = await _context.Parties
                    .Where(p => p.CompanyId == companyId && p.IsActive)
                    .Select(p => p.PartyName)
                    .ToListAsync(ct);
                var partyNameSet = new HashSet<string>(existingParties, StringComparer.OrdinalIgnoreCase);

                var existingProductNames = await _context.Products
                    .Where(p => p.CompanyId == companyId && p.IsActive)
                    .Select(p => p.ProductName)
                    .ToListAsync(ct);
                var productNameSet = new HashSet<string>(existingProductNames, StringComparer.OrdinalIgnoreCase);

                var existingProductCodes = await _context.Products
                    .IgnoreQueryFilters()
                    .Where(p => p.CompanyId == companyId)
                    .Select(p => p.ProductCode)
                    .ToListAsync(ct);
                var productCodeSet = new HashSet<string>(existingProductCodes, StringComparer.OrdinalIgnoreCase);

                int importedGroups = 0, importedAccounts = 0, importedParties = 0, importedProducts = 0, skippedDuplicates = 0;

                // 1. AccountGroups
                foreach (var g in preview.Groups)
                {
                    if (string.IsNullOrWhiteSpace(g.Name) || !groupSet.Add(g.Name))
                    {
                        skippedDuplicates++;
                        continue;
                    }

                    _context.AccountGroups.Add(new AccountGroup
                    {
                        CompanyId = companyId,
                        GroupName = g.Name.Length > 100 ? g.Name[..100] : g.Name,
                        Nature = g.Nature,
                        ParentGroupName = g.ParentGroup,
                        IsSystem = false,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    });
                    importedGroups++;
                }

                // 2. Ledgers (Parties & Accounts)
                int accCounter = 1;
                string NextAccountCode(string prefix)
                {
                    string code;
                    do
                    {
                        code = $"{prefix}{accCounter++:D4}";
                    } while (!accountCodeSet.Add(code));
                    return code;
                }

                foreach (var l in preview.Ledgers)
                {
                    if (string.IsNullOrWhiteSpace(l.Name)) continue;

                    if (l.Classification == "Party")
                    {
                        if (partyNameSet.Contains(l.Name) || accountNameSet.Contains(l.Name))
                        {
                            skippedDuplicates++;
                            continue;
                        }

                        bool isSupplier = string.Equals(l.PartyType, "Supplier", StringComparison.OrdinalIgnoreCase);
                        string accGroup = isSupplier ? "Sundry Creditors" : "Sundry Debtors";
                        var acc = new Account
                        {
                            CompanyId = companyId,
                            AccountCode = NextAccountCode("TLY-P-"),
                            AccountName = l.Name,
                            AccountGroup = accGroup,
                            Nature = isSupplier ? AccountNature.Credit : AccountNature.Debit,
                            OpeningBalance = l.OpeningBalance,
                            OpeningBalanceType = l.IsDebit ? "Dr" : "Cr",
                            IsSystem = false,
                            IsActive = true,
                            CreatedAt = DateTime.UtcNow,
                            CreatedBy = username
                        };
                        _context.Accounts.Add(acc);
                        accountNameSet.Add(l.Name);

                        var regType = !string.IsNullOrWhiteSpace(l.Gstin)
                            ? RegistrationType.Regular
                            : RegistrationType.Unregistered;

                        var party = new Party
                        {
                            CompanyId = companyId,
                            Account = acc,
                            PartyName = l.Name,
                            PartyType = l.PartyType ?? "Customer",
                            MobileNo = l.MobileNo,
                            Email = l.Email,
                            Address = l.Address,
                            GSTIN = l.Gstin ?? string.Empty,
                            RegistrationType = regType,
                            State = l.State,
                            StateCode = l.StateCode,
                            PAN = l.Pan,
                            AccountGroup = accGroup,
                            OpeningBalance = l.OpeningBalance,
                            OpeningBalanceType = l.IsDebit ? "Dr" : "Cr",
                            IsActive = true,
                            CreatedAt = DateTime.UtcNow,
                            CreatedBy = username
                        };
                        _context.Parties.Add(party);
                        partyNameSet.Add(l.Name);
                        importedParties++;
                    }
                    else
                    {
                        if (!accountNameSet.Add(l.Name))
                        {
                            skippedDuplicates++;
                            continue;
                        }

                        var nature = InferAccountNature(l.ParentGroup, l.IsDebit);
                        var acc = new Account
                        {
                            CompanyId = companyId,
                            AccountCode = NextAccountCode("TLY-A-"),
                            AccountName = l.Name,
                            AccountGroup = string.IsNullOrWhiteSpace(l.ParentGroup) ? "General" : l.ParentGroup,
                            Nature = nature,
                            OpeningBalance = l.OpeningBalance,
                            OpeningBalanceType = l.IsDebit ? "Dr" : "Cr",
                            IsSystem = false,
                            IsActive = true,
                            CreatedAt = DateTime.UtcNow,
                            CreatedBy = username
                        };
                        _context.Accounts.Add(acc);
                        importedAccounts++;
                    }
                }

                // 3. StockItems -> Products + Opening Stock Layers
                int prodCounter = 1;
                string NextProductCode()
                {
                    string code;
                    do
                    {
                        code = $"TLY-I-{prodCounter++:D4}";
                    } while (!productCodeSet.Add(code));
                    return code;
                }

                var newProductsWithStock = new List<(Product product, XmlStockItemPreviewDto dto)>();
                foreach (var s in preview.StockItems)
                {
                    if (string.IsNullOrWhiteSpace(s.Name) || !productNameSet.Add(s.Name))
                    {
                        skippedDuplicates++;
                        continue;
                    }

                    var product = new Product
                    {
                        CompanyId = companyId,
                        ProductCode = NextProductCode(),
                        ProductName = s.Name,
                        Category = s.StockGroup,
                        ProductGroup = s.StockGroup,
                        Unit = string.IsNullOrWhiteSpace(s.BaseUnit) ? "PCS" : s.BaseUnit,
                        UnitsPerBox = 1,
                        PurchasePrice = s.OpeningRate,
                        SalePrice = s.OpeningRate,
                        GSTPercent = s.GstPercent,
                        CurrentStock = s.OpeningQty,
                        HSNCode = s.HsnCode,
                        IsStockItem = true,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow,
                        CreatedBy = username
                    };
                    _context.Products.Add(product);
                    if (s.OpeningQty > 0m)
                        newProductsWithStock.Add((product, s));
                    importedProducts++;
                }

                await _context.SaveChangesAsync(ct);

                if (newProductsWithStock.Count > 0)
                {
                    var fy = await _context.FinancialYears
                        .Where(f => f.CompanyId == companyId && !f.IsClosed)
                        .OrderByDescending(f => f.IsCurrent)
                        .ThenByDescending(f => f.StartDate)
                        .FirstOrDefaultAsync(ct);

                    var wh = await _context.Warehouses
                        .Where(w => w.CompanyId == companyId && w.IsActive)
                        .OrderBy(w => w.Id)
                        .FirstOrDefaultAsync(ct);

                    if (fy != null && wh != null)
                    {
                        foreach (var (product, s) in newProductsWithStock)
                        {
                            _context.StockAdjustments.Add(new StockAdjustment
                            {
                                CompanyId = companyId,
                                FinancialYearId = fy.Id,
                                WarehouseId = wh.Id,
                                AdjustmentNo = $"XML-OB-{product.Id}",
                                AdjustmentDate = DateTime.SpecifyKind(fy.StartDate, DateTimeKind.Utc),
                                AdjustmentType = "Increase",
                                Remarks = $"XML opening stock for {product.ProductName}",
                                IsCancelled = false,
                                Lines = new List<StockAdjustmentLine>
                                {
                                    new()
                                    {
                                        CompanyId = companyId,
                                        ProductId = product.Id,
                                        Quantity = s.OpeningQty,
                                        UnitCost = s.OpeningRate,
                                        TotalValue = s.OpeningValue > 0 ? s.OpeningValue : (s.OpeningQty * s.OpeningRate),
                                        InventoryLayers = new List<InventoryLayer>
                                        {
                                            new()
                                            {
                                                CompanyId = companyId,
                                                ProductId = product.Id,
                                                FinancialYearId = fy.Id,
                                                WarehouseId = wh.Id,
                                                OriginalQty = s.OpeningQty,
                                                RemainingQty = s.OpeningQty,
                                                CostPrice = s.OpeningRate,
                                                LayerDate = DateTime.SpecifyKind(fy.StartDate, DateTimeKind.Utc),
                                                IsCancelled = false
                                            }
                                        }
                                    }
                                }
                            });
                        }
                        await _context.SaveChangesAsync(ct);
                    }
                }

                var result = new XmlMigrationCommitResultDto
                {
                    ImportedGroups = importedGroups,
                    ImportedAccounts = importedAccounts,
                    ImportedParties = importedParties,
                    ImportedProducts = importedProducts,
                    SkippedDuplicates = skippedDuplicates,
                    Warnings = preview.Warnings
                };

                _context.AuditLogs.Add(new AuditLog
                {
                    CompanyId = companyId,
                    Username = username,
                    ActorId = username,
                    ActorType = ActorType.User,
                    Action = "ImportCommitted",
                    EntityType = "Company",
                    EntityId = companyId,
                    NewValues = JsonSerializer.Serialize(new
                    {
                        importType = "XmlMigration",
                        importedGroups,
                        importedAccounts,
                        importedParties,
                        importedProducts,
                        skippedDuplicates,
                        sourceFile = preview.FileName
                    }),
                    Timestamp = DateTime.UtcNow
                });
                await _context.SaveChangesAsync(ct);

                if (transaction != null)
                {
                    await transaction.CommitAsync(ct);
                }

                return result;
            }
            catch
            {
                if (transaction != null)
                {
                    await transaction.RollbackAsync(ct);
                }
                throw;
            }
        }

        private static void ValidatePreview(XmlMigrationPreviewDto preview)
        {
            for (int i = 0; i < preview.Ledgers.Count; i++)
            {
                var l = preview.Ledgers[i];
                l.Name = (l.Name ?? string.Empty).Trim();
                l.Gstin = string.IsNullOrWhiteSpace(l.Gstin) ? string.Empty : l.Gstin.Trim().ToUpperInvariant();
                if (string.IsNullOrWhiteSpace(l.Name))
                    throw new ValidationException($"Ledger row {i + 1}: Name is required.");
                if (!string.IsNullOrEmpty(l.Gstin) && !GstinRegex.IsMatch(l.Gstin))
                    throw new ValidationException($"Ledger '{l.Name}': Invalid GSTIN '{l.Gstin}'.");
                if (l.OpeningBalance < 0m)
                    throw new ValidationException($"Ledger '{l.Name}': Opening balance cannot be negative (use Dr/Cr toggle instead).");
            }

            for (int i = 0; i < preview.StockItems.Count; i++)
            {
                var s = preview.StockItems[i];
                s.Name = (s.Name ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(s.Name))
                    throw new ValidationException($"Stock item row {i + 1}: Name is required.");
                if (s.GstPercent < 0m || s.GstPercent > 28m)
                    throw new ValidationException($"Stock item '{s.Name}': GST % must be between 0 and 28.");
                if (s.OpeningQty < 0m || s.OpeningRate < 0m)
                    throw new ValidationException($"Stock item '{s.Name}': Opening quantity and rate cannot be negative.");
            }
        }

        private static string ExtractXmlText(XmlMigrationRequestDto request)
        {
            if (request == null)
                throw new ValidationException("XML migration request is required.");

            string xml = request.XmlContent ?? string.Empty;
            if (string.IsNullOrWhiteSpace(xml) && !string.IsNullOrWhiteSpace(request.ContentBase64))
            {
                try
                {
                    var bytes = Convert.FromBase64String(request.ContentBase64);
                    xml = Encoding.UTF8.GetString(bytes);
                }
                catch (FormatException)
                {
                    throw new ValidationException("Invalid base64 XML content.");
                }
            }
            if (string.IsNullOrWhiteSpace(xml))
                throw new ValidationException("XML content cannot be empty.");

            // Strip UTF-8 BOM if present
            return xml.TrimStart('\uFEFF').Trim();
        }

        private static XmlMigrationPreviewDto ParseXDocumentSafely(string xml)
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreWhitespace = true,
                MaxCharactersInDocument = 20_000_000,
                MaxCharactersFromEntities = 1024
            };

            XDocument doc;
            using (var sr = new StringReader(xml))
            using (var reader = XmlReader.Create(sr, settings))
            {
                doc = XDocument.Load(reader, LoadOptions.None);
            }

            var preview = new XmlMigrationPreviewDto();
            var parentMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var groupElements = doc.Descendants().Where(e => e.Name.LocalName.Equals("GROUP", StringComparison.OrdinalIgnoreCase));
            foreach (var el in groupElements)
            {
                string name = ExtractXmlNodeName(el);
                if (string.IsNullOrWhiteSpace(name)) continue;
                string parent = ExtractChildValue(el, "PARENT");
                parentMap[name] = parent;
                preview.Groups.Add(new XmlGroupPreviewDto
                {
                    Name = name,
                    ParentGroup = parent,
                    Nature = InferAccountGroupNatureString(parent)
                });
            }

            var ledgerElements = doc.Descendants().Where(e => e.Name.LocalName.Equals("LEDGER", StringComparison.OrdinalIgnoreCase));
            foreach (var el in ledgerElements)
            {
                string name = ExtractXmlNodeName(el);
                if (string.IsNullOrWhiteSpace(name)) continue;
                string parent = ExtractChildValue(el, "PARENT");
                bool isDebtor = IsUnderGroup(parent, "Sundry Debtors", parentMap);
                bool isCreditor = IsUnderGroup(parent, "Sundry Creditors", parentMap);

                string gstin = FirstNonEmpty(
                    ExtractChildValue(el, "PARTYGSTIN"),
                    ExtractChildValue(el, "GSTIN"),
                    ExtractChildValue(el, "GSTREGISTRATIONNO")).Trim().ToUpperInvariant();
                string pan = ExtractChildValue(el, "INCOMETAXNUMBER").Trim().ToUpperInvariant();
                string state = FirstNonEmpty(
                    ExtractChildValue(el, "LEDSTATENAME"),
                    ExtractChildValue(el, "STATENAME")).Trim();

                string stateCode = gstin.Length >= 2 && GSTConstants.IsValidStateCode(gstin[..2])
                    ? gstin[..2]
                    : string.Empty;

                var addresses = el.Descendants()
                    .Where(x => x.Name.LocalName.Equals("ADDRESS", StringComparison.OrdinalIgnoreCase))
                    .Select(x => x.Value.Trim())
                    .Where(x => !string.IsNullOrEmpty(x))
                    .ToList();
                string address = string.Join(", ", addresses);

                string mobile = FirstNonEmpty(
                    ExtractChildValue(el, "LEDGERMOBILE"),
                    ExtractChildValue(el, "LEDGERPHONE")).Trim();
                string email = ExtractChildValue(el, "EMAIL").Trim();

                var (obAmount, isDebit) = ParseSignedAmount(
                    ExtractChildValue(el, "OPENINGBALANCE"),
                    defaultDebit: !isCreditor);

                preview.Ledgers.Add(new XmlLedgerPreviewDto
                {
                    Name = name,
                    ParentGroup = parent,
                    Classification = (isDebtor || isCreditor) ? "Party" : "Account",
                    PartyType = isDebtor ? "Customer" : (isCreditor ? "Supplier" : null),
                    Gstin = gstin,
                    Pan = pan,
                    State = state,
                    StateCode = stateCode,
                    Address = address,
                    MobileNo = mobile,
                    Email = email,
                    OpeningBalance = obAmount,
                    IsDebit = isDebit
                });
            }

            var stockElements = doc.Descendants().Where(e => e.Name.LocalName.Equals("STOCKITEM", StringComparison.OrdinalIgnoreCase));
            foreach (var el in stockElements)
            {
                string name = ExtractXmlNodeName(el);
                if (string.IsNullOrWhiteSpace(name)) continue;

                string parent = ExtractChildValue(el, "PARENT");
                string unit = FirstNonEmpty(ExtractChildValue(el, "BASEUNITS"), "PCS").Trim().ToUpperInvariant();
                if (unit.Length > 20) unit = unit[..20];

                string hsn = FirstNonEmpty(
                    ExtractChildValue(el, "HSNCODE"),
                    el.Descendants().FirstOrDefault(x => x.Name.LocalName.Equals("HSNCODE", StringComparison.OrdinalIgnoreCase))?.Value ?? string.Empty).Trim();

                decimal gstPercent = ParseNodeGstRate(el);
                decimal obQty = ParseLeadingDecimal(ExtractChildValue(el, "OPENINGBALANCE"));
                decimal obRate = ParseLeadingDecimal(ExtractChildValue(el, "OPENINGRATE"));
                var (obVal, _) = ParseSignedAmount(ExtractChildValue(el, "OPENINGVALUE"), defaultDebit: true);
                if (obRate == 0m && obQty > 0m && obVal > 0m)
                    obRate = Math.Round(obVal / obQty, 2, MidpointRounding.AwayFromZero);

                preview.StockItems.Add(new XmlStockItemPreviewDto
                {
                    Name = name,
                    StockGroup = parent,
                    BaseUnit = unit,
                    HsnCode = hsn,
                    GstPercent = gstPercent,
                    OpeningQty = Math.Abs(obQty),
                    OpeningRate = Math.Abs(obRate),
                    OpeningValue = Math.Abs(obVal)
                });
            }

            return preview;
        }

        private static string ExtractXmlNodeName(XElement el)
        {
            var attr = el.Attribute("NAME")?.Value?.Trim();
            if (!string.IsNullOrWhiteSpace(attr)) return attr;

            var childName = el.Elements().FirstOrDefault(x => x.Name.LocalName.Equals("NAME", StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
            if (!string.IsNullOrWhiteSpace(childName)) return childName;

            var listName = el.Descendants().FirstOrDefault(x => x.Name.LocalName.Equals("NAME", StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
            return listName ?? string.Empty;
        }

        private static string ExtractChildValue(XElement el, string localName)
        {
            return el.Elements()
                .FirstOrDefault(x => x.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase))
                ?.Value?.Trim() ?? string.Empty;
        }

        private static string FirstNonEmpty(params string[] values)
        {
            foreach (var v in values)
            {
                if (!string.IsNullOrWhiteSpace(v)) return v;
            }
            return string.Empty;
        }

        private static bool IsUnderGroup(string groupName, string targetAncestor, Dictionary<string, string> parentMap)
        {
            var current = groupName?.Trim() ?? string.Empty;
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int depth = 0; depth < 12 && !string.IsNullOrEmpty(current); depth++)
            {
                if (current.Equals(targetAncestor, StringComparison.OrdinalIgnoreCase) ||
                    current.Contains(targetAncestor, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (!visited.Add(current) || !parentMap.TryGetValue(current, out var parent))
                    break;
                current = parent;
            }
            return false;
        }

        private static (decimal amount, bool isDebit) ParseSignedAmount(string raw, bool defaultDebit)
        {
            if (string.IsNullOrWhiteSpace(raw)) return (0m, defaultDebit);
            var trimmed = raw.Trim();
            bool hasCr = trimmed.Contains("Cr", StringComparison.OrdinalIgnoreCase);
            bool hasDr = trimmed.Contains("Dr", StringComparison.OrdinalIgnoreCase);
            decimal val = ParseLeadingDecimal(trimmed);

            // Accounting XML convention: negative values typically denote Debit opening balances
            bool isDebit = hasDr ? true : (hasCr ? false : (val < 0 ? true : (val > 0 ? false : defaultDebit)));
            return (Math.Abs(val), isDebit);
        }

        private static decimal ParseLeadingDecimal(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return 0m;
            var m = Regex.Match(raw.Replace(",", ""), @"-?\d+(\.\d+)?");
            if (m.Success && decimal.TryParse(m.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
                return val;
            return 0m;
        }

        private static decimal ParseNodeGstRate(XElement stockItemEl)
        {
            // Support direct <RATEOFDUTY> / <GSTRATE> / nested RATEDETAILS.LIST
            var direct = FirstNonEmpty(
                ExtractChildValue(stockItemEl, "GSTRATE"),
                ExtractChildValue(stockItemEl, "RATEOFDUTY"));
            if (!string.IsNullOrWhiteSpace(direct))
            {
                var d = ParseLeadingDecimal(direct);
                if (d > 0m && d <= 100m) return d;
            }

            var igst = stockItemEl.Descendants()
                .FirstOrDefault(x =>
                    x.Name.LocalName.Equals("RATEDETAILS.LIST", StringComparison.OrdinalIgnoreCase) &&
                    x.Value.Contains("Integrated Tax", StringComparison.OrdinalIgnoreCase));
            if (igst != null)
            {
                var rate = ParseLeadingDecimal(ExtractChildValue(igst, "GSTRATE"));
                if (rate > 0m && rate <= 100m) return rate;
            }

            foreach (var rateEl in stockItemEl.Descendants().Where(x => x.Name.LocalName.Equals("GSTRATE", StringComparison.OrdinalIgnoreCase)))
            {
                var r = ParseLeadingDecimal(rateEl.Value);
                if (r > 0m && r <= 100m) return r;
            }
            return 0m;
        }

        private static string InferAccountGroupNatureString(string parentGroup)
        {
            var g = (parentGroup ?? string.Empty).ToLowerInvariant();
            if (g.Contains("income") || g.Contains("sales")) return "Income";
            if (g.Contains("expense") || g.Contains("purchase")) return "Expense";
            if (g.Contains("liab") || g.Contains("creditor") || g.Contains("capital") || g.Contains("loan") || g.Contains("duties") || g.Contains("tax")) return "Liability";
            return "Asset";
        }

        private static AccountNature InferAccountNature(string parentGroup, bool isDebit)
        {
            var g = (parentGroup ?? string.Empty).ToLowerInvariant();
            if (g.Contains("income") || g.Contains("sales") || g.Contains("creditor") || g.Contains("liab") || g.Contains("capital") || g.Contains("loan") || g.Contains("duties"))
                return AccountNature.Credit;
            if (g.Contains("expense") || g.Contains("purchase") || g.Contains("debtor") || g.Contains("asset") || g.Contains("cash") || g.Contains("bank"))
                return AccountNature.Debit;
            return isDebit ? AccountNature.Debit : AccountNature.Credit;
        }
    }
}
