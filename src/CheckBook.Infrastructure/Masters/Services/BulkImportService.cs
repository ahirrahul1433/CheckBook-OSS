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
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.AI;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.AI;
using CheckBook.Domain.Audit;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.AI;
using CheckBook.Infrastructure.Persistence;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CheckBook.Infrastructure.Masters.Services
{
    public class BulkImportService(
        ApplicationDbContext context,
        IProductService productService,
        IPartyService partyService,
        IAiModelProvider aiProvider,
        ILogger<BulkImportService>? logger = null,
        IAccountService? accountService = null,
        IOpeningBalancePostingService? openingBalancePostingService = null) : IBulkImportService
    {
        public const int MaxFileSizeBytes = 15 * 1024 * 1024;

        private readonly ApplicationDbContext _context = context;
        private readonly IProductService _productService = productService;
        private readonly IPartyService _partyService = partyService;
        private readonly IAiModelProvider _aiProvider = aiProvider;
        private readonly ILogger<BulkImportService>? _logger = logger;
        private readonly IAccountService _accountService = accountService ?? new AccountService(context);
        private readonly IOpeningBalancePostingService _openingBalancePostingService =
            openingBalancePostingService ?? new OpeningBalancePostingService(context);

        private static readonly Regex GstinRegex = new(
            @"^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$",
            RegexOptions.Compiled);

        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private static string NormalizeEntityType(string entityType)
        {
            return entityType.Trim().ToLowerInvariant() switch
            {
                "product" or "products" => "Product",
                "customer" or "customers" => "Customer",
                "supplier" or "suppliers" => "Supplier",
                "account" or "accounts" or "ledger" or "ledgers" => "Account",
                _ => throw new BusinessException($"Unsupported entityType '{entityType}'. Expected Product, Customer, Supplier, or Account.")
            };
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

        private static string NormalizeAlias(string alias)
        {
            var sb = new StringBuilder(alias.Length);
            foreach (var ch in alias.Trim())
            {
                if (char.IsLetterOrDigit(ch))
                    sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        public async Task<BulkImportParseResponseDto> ParseAsync(
            int companyId,
            string entityType,
            byte[] fileBytes,
            string fileName,
            string contentType,
            CancellationToken ct = default)
        {
            if (fileBytes == null || fileBytes.Length == 0)
                throw new BusinessException("Import file is required.");
            if (fileBytes.Length > MaxFileSizeBytes)
                throw new BusinessException("Import file exceeds maximum size of 15 MB.");

            var normalizedEntity = NormalizeEntityType(entityType);
            var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();

            List<BulkImportRowDto> rows;
            string sourceFormat;

            if (ext == ".csv" || contentType.Contains("csv", StringComparison.OrdinalIgnoreCase))
            {
                sourceFormat = "CSV";
                rows = ParseCsv(fileBytes, normalizedEntity);
            }
            else if (ext == ".xlsx" || contentType.Contains("spreadsheetml", StringComparison.OrdinalIgnoreCase))
            {
                sourceFormat = "XLSX";
                rows = ParseXlsx(fileBytes, normalizedEntity);
            }
            else if (ext == ".xls")
            {
                if (fileBytes.Length >= 4 &&
                    fileBytes[0] == 0x50 && fileBytes[1] == 0x4B &&
                    fileBytes[2] == 0x03 && fileBytes[3] == 0x04)
                {
                    sourceFormat = "XLS";
                    rows = ParseXlsx(fileBytes, normalizedEntity);
                }
                else
                {
                    throw new BusinessException("Legacy binary .xls format is not supported. Please save as .xlsx or .csv.");
                }
            }
            else if (ext is ".pdf" or ".png" or ".jpg" or ".jpeg" or ".webp")
            {
                sourceFormat = ext.TrimStart('.').ToUpperInvariant();
                var mime = ext switch
                {
                    ".pdf" => "application/pdf",
                    ".png" => "image/png",
                    ".webp" => "image/webp",
                    _ => "image/jpeg"
                };
                rows = await ParseWithAiAsync(companyId, normalizedEntity, fileBytes, mime, ct);
            }
            else
            {
                throw new BusinessException($"Unsupported file format '{ext}'. Supported: .xlsx, .csv, .pdf, .png, .jpg, .webp.");
            }

            await ValidateAndFlagDuplicatesAsync(companyId, normalizedEntity, rows, ct);

            return new BulkImportParseResponseDto
            {
                EntityType = normalizedEntity,
                SourceFormat = sourceFormat,
                Rows = rows
            };
        }

        private static readonly HashSet<string> ProductHeaderTokens = new(StringComparer.OrdinalIgnoreCase)
        {
            "productname", "item", "itemname", "name",
            "productcode", "code", "itemcode", "sku",
            "category", "productcategory", "productgroup", "group", "groupname",
            "hsncode", "hsn", "hsnsac", "unit", "uom",
            "unitsperbox", "pcs/box", "pcsbox", "volumeperunit", "volume",
            "gstpercent", "gst", "tax", "taxpercent", "gstpct",
            "purchaserate", "purchaseprice", "purchrate", "purcrate", "purrate", "cost", "costprice",
            "salerate", "salesrate", "saleprice", "rate", "sellingprice", "price", "mrp",
            "reorderlevel", "reorder", "minstock",
            "openingstock", "opqty", "openingqty", "opening", "qty", "stock",
            "asondate", "openingdate",
            "description", "alias", "aliases"
        };

        private static readonly HashSet<string> PartyHeaderTokens = new(StringComparer.OrdinalIgnoreCase)
        {
            "accountname", "partyname", "firmname", "businessname", "ledgername", "customername", "suppliername", "name",
            "accountcode", "ledgercode", "code",
            "city", "cityname", "route", "station",
            "area", "locality", "pincode", "pin", "postalcode", "zip",
            "mobileno", "mobile", "phone", "phoneno", "contact",
            "gstin", "gstno", "gstnumber", "pan", "pannumber", "panno",
            "registrationtype", "regtype", "gsttype",
            "statecode", "state",
            "creditdays", "days", "crdays",
            "openingbalance", "opening", "opbal", "balance",
            "drcr", "balancetype", "openingbalancetype", "obtype", "asondate", "openingdate",
            "contactperson", "tradername", "previousname", "alias", "aliasname",
            "address", "email", "accountgroup", "group", "groupname", "creditlimit",
            "sourceledgerid", "ledgerid", "externalid"
        };

        private static bool IsHeaderRow(List<string> normalizedCells, string entityType)
        {
            var tokens = entityType == "Product" ? ProductHeaderTokens : PartyHeaderTokens;
            int matches = 0;
            foreach (var cell in normalizedCells)
            {
                if (!string.IsNullOrEmpty(cell) && tokens.Contains(cell))
                {
                    matches++;
                    if (matches >= 2) return true;
                }
            }
            return false;
        }

        private List<BulkImportRowDto> ParseCsv(byte[] fileBytes, string entityType)
        {
            var text = Encoding.UTF8.GetString(fileBytes);
            var lines = SplitCsvLines(text);
            if (lines.Count < 2)
                throw new BusinessException("CSV file must contain a header row and at least one data row.");

            int headerIndex = -1;
            int firstNonEmptyIndex = -1;
            List<string>? headers = null;
            int nonEmptyScanned = 0;

            for (int i = 0; i < lines.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var cells = ParseCsvRow(lines[i]);
                if (cells.All(string.IsNullOrWhiteSpace)) continue;

                if (firstNonEmptyIndex == -1) firstNonEmptyIndex = i;
                nonEmptyScanned++;

                var normalized = cells.Select(NormalizeHeader).ToList();
                if (IsHeaderRow(normalized, entityType))
                {
                    headerIndex = i;
                    headers = normalized;
                    break;
                }

                if (nonEmptyScanned >= 15) break;
            }

            if (headerIndex == -1)
            {
                headerIndex = firstNonEmptyIndex >= 0 ? firstNonEmptyIndex : 0;
                headers = ParseCsvRow(lines[headerIndex]).Select(NormalizeHeader).ToList();
            }

            var rows = new List<BulkImportRowDto>();
            for (int i = headerIndex + 1; i < lines.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var cells = ParseCsvRow(lines[i]);
                if (cells.All(string.IsNullOrWhiteSpace)) continue;
                rows.Add(MapCellsToRow(i + 1, headers!, cells, entityType));
            }

            return rows;
        }

        private List<BulkImportRowDto> ParseXlsx(byte[] fileBytes, string entityType)
        {
            using var ms = new MemoryStream(fileBytes);
            using var wb = new XLWorkbook(ms);
            var ws = wb.Worksheets.FirstOrDefault()
                ?? throw new BusinessException("Excel workbook contains no worksheets.");

            var range = ws.RangeUsed();
            if (range == null || range.RowCount() < 2)
                throw new BusinessException("Excel sheet must contain a header row and at least one data row.");

            const int MaxXlsxRows = 10_000;
            const int MaxXlsxCols = 100;
            if (range.RowCount() > MaxXlsxRows || range.ColumnCount() > MaxXlsxCols)
                throw new ValidationException($"Excel sheet exceeds maximum supported dimensions ({MaxXlsxRows} rows x {MaxXlsxCols} columns).");

            var colCount = range.ColumnCount();
            var firstSheetRow = range.RangeAddress.FirstAddress.RowNumber;
            int headerRow = -1;
            int firstNonEmptyRow = -1;
            List<string>? headers = null;
            int nonEmptyScanned = 0;

            for (int r = 1; r <= range.RowCount(); r++)
            {
                var normalized = new List<string>(colCount);
                bool anyNonEmpty = false;
                for (int c = 1; c <= colCount; c++)
                {
                    var val = range.Cell(r, c).GetFormattedString().Trim();
                    if (!string.IsNullOrEmpty(val)) anyNonEmpty = true;
                    normalized.Add(NormalizeHeader(val));
                }
                if (!anyNonEmpty) continue;

                if (firstNonEmptyRow == -1) firstNonEmptyRow = r;
                nonEmptyScanned++;

                if (IsHeaderRow(normalized, entityType))
                {
                    headerRow = r;
                    headers = normalized;
                    break;
                }

                if (nonEmptyScanned >= 15) break;
            }

            if (headerRow == -1)
            {
                headerRow = firstNonEmptyRow > 0 ? firstNonEmptyRow : 1;
                headers = new List<string>(colCount);
                for (int c = 1; c <= colCount; c++)
                {
                    headers.Add(NormalizeHeader(range.Cell(headerRow, c).GetFormattedString()));
                }
            }

            var rows = new List<BulkImportRowDto>();
            for (int r = headerRow + 1; r <= range.RowCount(); r++)
            {
                var cells = new List<string>(colCount);
                bool anyNonEmpty = false;
                for (int c = 1; c <= colCount; c++)
                {
                    var val = range.Cell(r, c).GetFormattedString().Trim();
                    if (!string.IsNullOrEmpty(val)) anyNonEmpty = true;
                    cells.Add(val);
                }
                if (!anyNonEmpty) continue;
                rows.Add(MapCellsToRow(firstSheetRow + r - 1, headers!, cells, entityType));
            }

            return rows;
        }

        private static BulkImportRowDto MapCellsToRow(
            int rowNumber,
            List<string> headers,
            List<string> cells,
            string entityType)
        {
            var dto = new BulkImportRowDto
            {
                RowNumber = rowNumber,
                OriginalRowNumber = rowNumber
            };

            string Get(params string[] keys)
            {
                foreach (var key in keys)
                {
                    for (int i = 0; i < headers.Count && i < cells.Count; i++)
                    {
                        if (headers[i] == key && !string.IsNullOrWhiteSpace(cells[i]))
                            return cells[i].Trim();
                    }
                }
                return string.Empty;
            }

            decimal GetDecStrict(string columnLabel, params string[] keys)
            {
                var raw = Get(keys);
                if (string.IsNullOrWhiteSpace(raw)) return 0m;
                var cleaned = raw.Replace(",", "").Replace("₹", "").Replace("%", "").Replace("Rs.", "", StringComparison.OrdinalIgnoreCase).Trim();
                if (decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
                    return val;

                dto.ValidationErrors.Add($"Row {rowNumber}: Invalid numeric value '{raw}' in {columnLabel}.");
                return 0m;
            }

            int GetIntStrict(string columnLabel, params string[] keys)
            {
                var raw = Get(keys);
                if (string.IsNullOrWhiteSpace(raw)) return 0;
                var cleaned = raw.Replace(",", "").Trim();
                if (int.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
                    return val;

                dto.ValidationErrors.Add($"Row {rowNumber}: Invalid integer value '{raw}' in {columnLabel}.");
                return 0;
            }

            (decimal signedBalance, string obType) GetSignedBalanceStrict(params string[] keys)
            {
                var raw = Get(keys).Trim();
                var drCrRaw = Get("drcr", "balancetype", "openingbalancetype", "obtype").Trim();

                string explicitType = string.Empty;
                if (!string.IsNullOrEmpty(drCrRaw))
                {
                    if (drCrRaw.Equals("CR", StringComparison.OrdinalIgnoreCase) ||
                        drCrRaw.Equals("CREDIT", StringComparison.OrdinalIgnoreCase))
                    {
                        explicitType = "Cr";
                    }
                    else if (drCrRaw.Equals("DR", StringComparison.OrdinalIgnoreCase) ||
                             drCrRaw.Equals("DB", StringComparison.OrdinalIgnoreCase) ||
                             drCrRaw.Equals("DEBIT", StringComparison.OrdinalIgnoreCase))
                    {
                        explicitType = "Dr";
                    }
                    else
                    {
                        dto.ValidationErrors.Add($"Row {rowNumber}: Invalid Dr/Cr value '{drCrRaw}'. Expected 'Dr' or 'Cr'.");
                    }
                }

                if (string.IsNullOrEmpty(raw)) return (0m, explicitType);

                bool endsWithCr = raw.EndsWith("CR", StringComparison.OrdinalIgnoreCase);
                bool endsWithDr = raw.EndsWith("DB", StringComparison.OrdinalIgnoreCase) ||
                                  raw.EndsWith("DR", StringComparison.OrdinalIgnoreCase);

                var cleaned = raw
                    .Replace(",", "", StringComparison.Ordinal)
                    .Replace("₹", "", StringComparison.Ordinal)
                    .Replace("Rs.", "", StringComparison.OrdinalIgnoreCase)
                    .Replace("DR", "", StringComparison.OrdinalIgnoreCase)
                    .Replace("DB", "", StringComparison.OrdinalIgnoreCase)
                    .Replace("CR", "", StringComparison.OrdinalIgnoreCase)
                    .Trim();

                if (!decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
                {
                    dto.ValidationErrors.Add($"Row {rowNumber}: Invalid Opening Balance '{raw}'.");
                    return (0m, explicitType);
                }

                bool isCr = endsWithCr || explicitType == "Cr";
                bool isDr = endsWithDr || explicitType == "Dr";
                string resolvedType = isCr ? "Cr" : (isDr ? "Dr" : explicitType);

                bool isCustomer = string.Equals(entityType, "Customer", StringComparison.OrdinalIgnoreCase);
                bool isSupplier = string.Equals(entityType, "Supplier", StringComparison.OrdinalIgnoreCase);
                if ((isCustomer && isCr) || (isSupplier && isDr))
                {
                    val = -Math.Abs(val);
                }
                else if (isCr && string.Equals(entityType, "Account", StringComparison.OrdinalIgnoreCase))
                {
                    resolvedType = "Cr";
                }

                return (val, resolvedType);
            }

            DateTime? GetDateStrict(params string[] keys)
            {
                var raw = Get(keys).Trim();
                if (string.IsNullOrEmpty(raw)) return null;

                string[] formats =
                [
                    "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy",
                    "yyyy-MM-dd", "dd/MM/yy", "d/M/yy", "dd-MM-yy",
                    "dd-MMM-yyyy", "d-MMM-yyyy", "dd-MMM-yy"
                ];

                if (DateTime.TryParseExact(raw, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact))
                    return DateTime.SpecifyKind(exact.Date, DateTimeKind.Utc);

                if (DateTime.TryParse(raw, CultureInfo.GetCultureInfo("en-IN"), DateTimeStyles.None, out var parsedIn))
                    return DateTime.SpecifyKind(parsedIn.Date, DateTimeKind.Utc);

                if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedInv))
                    return DateTime.SpecifyKind(parsedInv.Date, DateTimeKind.Utc);

                dto.ValidationErrors.Add($"Row {rowNumber}: Invalid Opening Date '{raw}'.");
                return null;
            }

            if (entityType == "Product")
            {
                dto.ProductName = Get("productname", "item", "itemname", "name");
                dto.ProductCode = Get("productcode", "code", "itemcode", "sku");
                dto.Category = Get("category", "productcategory");
                dto.ProductGroup = Get("productgroup", "group", "groupname");
                dto.HsnCode = Get("hsncode", "hsn", "hsnsac");
                var unit = Get("unit", "uom");
                dto.Unit = string.IsNullOrWhiteSpace(unit) ? "PCS" : unit;
                var upb = (int)GetDecStrict("Units Per Box", "unitsperbox", "pcs/box", "pcsbox");
                dto.UnitsPerBox = upb > 0 ? upb : 1;
                dto.VolumePerUnit = Get("volumeperunit", "volume");
                dto.GstPercent = GetDecStrict("GST %", "gstpercent", "gst", "tax", "taxpercent", "gstpct");
                dto.PurchasePrice = GetDecStrict("Purchase Price", "purchaserate", "purchaseprice", "purchrate", "purcrate", "purrate", "cost", "costprice");
                dto.SalePrice = GetDecStrict("Sale Price", "salerate", "salesrate", "saleprice", "rate", "sellingprice", "price");
                dto.MRP = GetDecStrict("MRP", "mrp");
                dto.ReorderLevel = GetDecStrict("Reorder Level", "reorderlevel", "reorder", "minstock");
                dto.OpeningStock = GetDecStrict("Opening Stock", "openingstock", "opqty", "openingqty", "opening", "qty", "stock");
                dto.OpeningDate = GetDateStrict("asondate", "openingdate", "openingasondate", "stockdate");
                dto.OpeningAsOnDate = dto.OpeningDate;
                dto.Description = Get("description", "alias", "aliases");
            }
            else if (entityType == "Account")
            {
                dto.AccountName = Get("accountname", "ledgername", "name", "partyname");
                dto.PartyName = dto.AccountName;
                dto.AccountCode = Get("accountcode", "ledgercode", "code");
                dto.AccountGroup = Get("accountgroup", "group", "groupname");
                dto.SourceLedgerId = Get("sourceledgerid", "ledgerid", "externalid");
                var (bal, obType) = GetSignedBalanceStrict("openingbalance", "opening", "opbal", "balance");
                dto.OpeningBalance = bal;
                dto.OpeningBalanceType = obType;
                dto.OpeningDate = GetDateStrict("asondate", "openingdate", "openingasondate", "obdate");
                dto.OpeningAsOnDate = dto.OpeningDate;
            }
            else
            {
                dto.PartyName = Get("accountname", "partyname", "firmname", "businessname", "ledgername", "name", "customername", "suppliername");
                dto.ContactPerson = Get("contactperson", "contactname");
                dto.AliasName = Get("tradername", "customertradername", "previousname", "alias", "aliasname");
                dto.Address = Get("address", "addr");
                dto.Email = Get("email", "emailid", "mail");
                dto.AccountGroup = Get("accountgroup", "group", "groupname");
                dto.City = Get("city", "cityname", "route", "station");
                dto.Area = Get("area", "locality");
                dto.Pincode = Get("pincode", "pin", "postalcode", "zip");
                dto.MobileNo = Get("mobileno", "mobile", "phone", "phoneno", "contact");
                dto.Gstin = Get("gstin", "gstno", "gstnumber").ToUpperInvariant();
                dto.PAN = Get("pan", "pannumber", "panno").ToUpperInvariant();
                dto.RegistrationType = Get("registrationtype", "regtype", "gsttype");
                dto.StateCode = Get("statecode", "state");
                if (string.IsNullOrWhiteSpace(dto.StateCode) && dto.Gstin.Length >= 2 && char.IsDigit(dto.Gstin[0]) && char.IsDigit(dto.Gstin[1]))
                {
                    dto.StateCode = dto.Gstin[..2];
                }
                dto.CreditDays = GetIntStrict("Credit Days", "creditdays", "days", "crdays");
                dto.CreditLimit = GetDecStrict("Credit Limit", "creditlimit", "limit");
                var (bal, obType) = GetSignedBalanceStrict("openingbalance", "opening", "opbal", "balance");
                dto.OpeningBalance = bal;
                dto.OpeningBalanceType = obType;
                dto.OpeningDate = GetDateStrict("asondate", "openingdate", "openingasondate", "obdate");
                dto.OpeningAsOnDate = dto.OpeningDate;
                dto.SourceLedgerId = Get("sourceledgerid", "ledgerid", "externalid");
            }

            return dto;
        }

        private async Task<List<BulkImportRowDto>> ParseWithAiAsync(
            int companyId,
            string entityType,
            byte[] fileBytes,
            string mimeType,
            CancellationToken ct)
        {
            var settings = await _context.CompanyAiSettings
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);

            if (settings == null ||
                settings.PrimaryProvider == AiProviderType.Deterministic ||
                (!settings.AllowExternalProvider && settings.PrimaryProvider != AiProviderType.Ollama))
            {
                throw new BusinessException(
                    "AI bulk extraction from PDF/Photo requires an external AI provider enabled in AI Settings (or local Ollama).");
            }

            var schemaHint = entityType == "Product"
                ? """{ "rows": [{ "productName": string, "productCode": string, "hsnCode": string, "unit": string, "gstPercent": number, "purchasePrice": number, "salePrice": number }] }"""
                : entityType == "Account"
                    ? """{ "rows": [{ "accountName": string, "accountCode": string, "accountGroup": string, "openingBalance": number, "openingBalanceType": string }] }"""
                    : """{ "rows": [{ "partyName": string, "city": string, "mobileNo": string, "gstin": string, "stateCode": string, "creditDays": number, "openingBalance": number }] }""";

            var systemPrompt =
                $"Extract all {entityType} master records from this document/image as strict JSON matching: {schemaHint}. " +
                "Return only valid JSON.";

            var aiJson = await _aiProvider.GenerateMultimodalJsonAsync(
                systemPrompt,
                $"Extract {entityType} list for bulk import.",
                fileBytes,
                mimeType,
                ct);

            if (string.IsNullOrWhiteSpace(aiJson))
                throw new BusinessException("AI provider returned an empty response for this file.");

            var parsed = TryParseAiRows(aiJson);
            for (int i = 0; i < parsed.Count; i++)
            {
                parsed[i].RowNumber = i + 1;
                parsed[i].OriginalRowNumber = i + 1;
                if (string.IsNullOrWhiteSpace(parsed[i].Unit))
                    parsed[i].Unit = "PCS";
            }
            return parsed;
        }

        private List<BulkImportRowDto> TryParseAiRows(string rawJson)
        {
            var cleaned = MultimodalOrderParser.ExtractJsonPayload(rawJson, allowArray: true);

            try
            {
                using var doc = JsonDocument.Parse(cleaned);
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    return JsonSerializer.Deserialize<List<BulkImportRowDto>>(cleaned, JsonOpts) ?? [];
                }
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("rows", out var rowsEl))
                {
                    return JsonSerializer.Deserialize<List<BulkImportRowDto>>(rowsEl.GetRawText(), JsonOpts) ?? [];
                }
            }
            catch (JsonException ex)
            {
                _logger?.LogWarning(ex, "Failed to parse AI bulk import JSON. Preview: {Preview}", MultimodalOrderParser.SanitizePreview(rawJson));
                throw new BusinessException("AI response could not be parsed as structured import rows.");
            }

            return [];
        }

        private async Task ValidateAndFlagDuplicatesAsync(
            int companyId,
            string entityType,
            List<BulkImportRowDto> rows,
            CancellationToken ct)
        {
            if (entityType == "Product")
            {
                var existing = await _context.Products
                    .AsNoTracking()
                    .Where(p => p.CompanyId == companyId && p.IsActive)
                    .Select(p => new { p.ProductName, p.ProductCode })
                    .ToListAsync(ct);

                var existingNames = existing.Select(x => x.ProductName.Trim().ToLowerInvariant()).ToHashSet();
                var existingCodes = existing.Select(x => x.ProductCode.Trim().ToLowerInvariant()).ToHashSet();
                var seenNames = new HashSet<string>();
                var seenCodes = new HashSet<string>();

                foreach (var row in rows)
                {
                    if (row.OriginalRowNumber <= 0) row.OriginalRowNumber = row.RowNumber;
                    row.IsDuplicate = false;
                    row.DuplicateReason = null;
                    row.MatchStatus = string.Empty;
                    if (string.IsNullOrWhiteSpace(row.ProductName))
                        row.ValidationErrors.Add("Product Name is required.");
                    if (row.GstPercent < 0 || row.GstPercent > 28)
                        row.ValidationErrors.Add("GST % must be between 0 and 28.");
                    if (row.PurchasePrice < 0 || row.SalePrice < 0)
                        row.ValidationErrors.Add("Prices cannot be negative.");
                    if (row.ReorderLevel < 0 || row.OpeningStock < 0)
                        row.ValidationErrors.Add("Stock and reorder level cannot be negative.");

                    var nameKey = row.ProductName.Trim().ToLowerInvariant();
                    var codeKey = row.ProductCode.Trim().ToLowerInvariant();

                    if (!string.IsNullOrEmpty(nameKey) && (existingNames.Contains(nameKey) || !seenNames.Add(nameKey)))
                    {
                        row.IsDuplicate = true;
                        row.MatchStatus = "Duplicate";
                        row.DuplicateReason = "Duplicate Product Name";
                    }
                    else if (!string.IsNullOrEmpty(codeKey) && (existingCodes.Contains(codeKey) || !seenCodes.Add(codeKey)))
                    {
                        row.IsDuplicate = true;
                        row.MatchStatus = "Duplicate";
                        row.DuplicateReason = "Duplicate Product Code";
                    }
                }
            }
            else if (entityType == "Account")
            {
                var existingAccounts = await _context.Accounts
                    .AsNoTracking()
                    .Where(a => a.CompanyId == companyId && a.IsActive)
                    .Select(a => new { a.AccountName, a.AccountCode })
                    .ToListAsync(ct);

                var accountGroups = await _context.AccountGroups
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(g => g.CompanyId == companyId)
                    .ToListAsync(ct);

                var existingNames = existingAccounts.Select(x => x.AccountName.Trim().ToLowerInvariant()).ToHashSet();
                var existingCodes = existingAccounts
                    .Where(x => !string.IsNullOrWhiteSpace(x.AccountCode))
                    .Select(x => x.AccountCode.Trim().ToLowerInvariant())
                    .ToHashSet();
                var seenNames = new HashSet<string>();
                var seenCodes = new HashSet<string>();

                foreach (var row in rows)
                {
                    if (row.OriginalRowNumber <= 0) row.OriginalRowNumber = row.RowNumber;
                    row.IsDuplicate = false;
                    row.DuplicateReason = null;
                    row.MatchStatus = string.Empty;

                    var effectiveName = !string.IsNullOrWhiteSpace(row.AccountName) ? row.AccountName : row.PartyName;
                    row.AccountName = effectiveName;

                    if (string.IsNullOrWhiteSpace(effectiveName))
                        row.ValidationErrors.Add("Account Name is required.");

                    if (string.IsNullOrWhiteSpace(row.AccountGroup))
                    {
                        row.ValidationErrors.Add("Account Group is required.");
                    }
                    else if (accountGroups.Count > 0)
                    {
                        var matchedGroup = accountGroups.FirstOrDefault(g =>
                            string.Equals(g.GroupName.Trim(), row.AccountGroup.Trim(), StringComparison.OrdinalIgnoreCase));
                        if (matchedGroup == null)
                        {
                            row.ValidationErrors.Add($"Account Group '{row.AccountGroup}' does not exist.");
                        }
                        else if (!matchedGroup.IsActive)
                        {
                            row.ValidationErrors.Add($"Account Group '{matchedGroup.GroupName}' is inactive.");
                        }
                    }

                    var nameKey = effectiveName.Trim().ToLowerInvariant();
                    var codeKey = row.AccountCode.Trim().ToLowerInvariant();

                    if (!string.IsNullOrEmpty(nameKey) && (existingNames.Contains(nameKey) || !seenNames.Add(nameKey)))
                    {
                        row.IsDuplicate = true;
                        row.MatchStatus = "Duplicate";
                        row.DuplicateReason = "Duplicate Account Name";
                    }
                    else if (!string.IsNullOrEmpty(codeKey) && (existingCodes.Contains(codeKey) || !seenCodes.Add(codeKey)))
                    {
                        row.IsDuplicate = true;
                        row.MatchStatus = "Duplicate";
                        row.DuplicateReason = "Duplicate Account Code";
                    }
                }
            }
            else
            {
                var existingParties = await _context.Parties
                    .AsNoTracking()
                    .Where(p => p.CompanyId == companyId && p.IsActive)
                    .Select(p => new { p.Id, p.PartyName, p.GSTIN, p.MobileNo })
                    .ToListAsync(ct);

                var existingAliases = await _context.PartyAliases
                    .AsNoTracking()
                    .Where(a => a.CompanyId == companyId)
                    .Select(a => new { a.PartyId, a.AliasName, a.NormalizedAlias })
                    .ToListAsync(ct);

                var existingNames = existingParties.Select(x => x.PartyName.Trim().ToLowerInvariant()).ToHashSet();
                var aliasMap = existingAliases
                    .GroupBy(a => a.NormalizedAlias)
                    .ToDictionary(g => g.Key, g => g.First());
                var gstinMap = existingParties
                    .Where(p => !string.IsNullOrWhiteSpace(p.GSTIN))
                    .GroupBy(p => p.GSTIN.Trim().ToUpperInvariant())
                    .ToDictionary(g => g.Key, g => g.First());
                var mobileMap = existingParties
                    .Where(p => !string.IsNullOrWhiteSpace(p.MobileNo))
                    .GroupBy(p => p.MobileNo.Trim())
                    .ToDictionary(g => g.Key, g => g.First());

                var seenNames = new HashSet<string>();
                var seenGstins = new HashSet<string>();
                var seenMobiles = new HashSet<string>();

                foreach (var row in rows)
                {
                    if (row.OriginalRowNumber <= 0) row.OriginalRowNumber = row.RowNumber;
                    row.IsDuplicate = false;
                    row.DuplicateReason = null;
                    row.MatchStatus = string.Empty;
                    row.NeedsReview = false;
                    row.ReviewReason = null;
                    row.MatchedPartyId = null;

                    if (string.IsNullOrWhiteSpace(row.PartyName))
                        row.ValidationErrors.Add("Party Name is required.");
                    if (!string.IsNullOrWhiteSpace(row.Gstin) && !GstinRegex.IsMatch(row.Gstin.Trim().ToUpperInvariant()))
                        row.ValidationErrors.Add("Invalid GSTIN format.");
                    if (row.CreditDays < 0)
                        row.ValidationErrors.Add("Credit days cannot be negative.");
                    if (!string.IsNullOrWhiteSpace(row.RegistrationType) &&
                        !Enum.TryParse<RegistrationType>(row.RegistrationType.Trim(), true, out _))
                    {
                        row.ValidationErrors.Add($"Invalid RegistrationType '{row.RegistrationType}'.");
                    }

                    var nameKey = row.PartyName.Trim().ToLowerInvariant();
                    var normNameAlias = NormalizeAlias(row.PartyName);
                    var normAlias = NormalizeAlias(row.AliasName);
                    var gstinKey = row.Gstin.Trim().ToUpperInvariant();
                    var mobileKey = row.MobileNo.Trim();

                    if (!string.IsNullOrEmpty(nameKey) && (existingNames.Contains(nameKey) || !seenNames.Add(nameKey)))
                    {
                        row.IsDuplicate = true;
                        row.MatchStatus = "Duplicate";
                        row.DuplicateReason = $"Duplicate {entityType} Name";
                    }
                    else if (!string.IsNullOrEmpty(normNameAlias) && aliasMap.TryGetValue(normNameAlias, out var matchedByName))
                    {
                        row.IsDuplicate = true;
                        row.MatchStatus = "ExistingPartyMatch";
                        row.MatchedPartyId = matchedByName.PartyId;
                        row.DuplicateReason = $"Matches existing party alias '{matchedByName.AliasName}'";
                    }
                    else if (!string.IsNullOrEmpty(normAlias) && aliasMap.TryGetValue(normAlias, out var matchedByAlias))
                    {
                        row.IsDuplicate = true;
                        row.MatchStatus = "ExistingPartyMatch";
                        row.MatchedPartyId = matchedByAlias.PartyId;
                        row.DuplicateReason = $"Alias '{row.AliasName}' matches existing party";
                    }
                    else
                    {
                        if (!string.IsNullOrEmpty(gstinKey))
                        {
                            if (gstinMap.TryGetValue(gstinKey, out var gstParty))
                            {
                                row.NeedsReview = true;
                                row.MatchStatus = "PotentialDuplicateReview";
                                row.MatchedPartyId = gstParty.Id;
                                row.ReviewReason = $"Potential duplicate: GSTIN '{gstinKey}' already used by '{gstParty.PartyName}'.";
                            }
                            else if (!seenGstins.Add(gstinKey))
                            {
                                row.NeedsReview = true;
                                row.MatchStatus = "PotentialDuplicateReview";
                                row.ReviewReason = $"Potential duplicate: GSTIN '{gstinKey}' appears multiple times in this file.";
                            }
                        }

                        if (!row.NeedsReview && !string.IsNullOrEmpty(mobileKey))
                        {
                            if (mobileMap.TryGetValue(mobileKey, out var mobParty))
                            {
                                row.NeedsReview = true;
                                row.MatchStatus = "PotentialDuplicateReview";
                                row.MatchedPartyId = mobParty.Id;
                                row.ReviewReason = $"Potential duplicate: Mobile '{mobileKey}' already used by '{mobParty.PartyName}'.";
                            }
                            else if (!seenMobiles.Add(mobileKey))
                            {
                                row.NeedsReview = true;
                                row.MatchStatus = "PotentialDuplicateReview";
                                row.ReviewReason = $"Potential duplicate: Mobile '{mobileKey}' appears multiple times in this file.";
                            }
                        }
                    }
                }
            }
        }

        public async Task<BulkImportCommitResponseDto> CommitAsync(
            int companyId,
            string username,
            BulkImportCommitRequestDto request,
            CancellationToken ct = default)
        {
            var normalizedEntity = NormalizeEntityType(request.EntityType);
            var response = new BulkImportCommitResponseDto();

            if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
            {
                var key = request.IdempotencyKey.Trim();
                var existingBatch = await _context.ImportBatches
                    .AsNoTracking()
                    .FirstOrDefaultAsync(b => b.CompanyId == companyId && b.IdempotencyKey == key && b.Status == "Committed", ct);

                if (existingBatch != null)
                {
                    return new BulkImportCommitResponseDto
                    {
                        ImportedCount = existingBatch.ImportedCount,
                        SkippedCount = existingBatch.SkippedCount,
                        ReconciliationSummary = new BulkImportReconciliationSummaryDto
                        {
                            BatchId = existingBatch.Id,
                            ImportedCount = existingBatch.ImportedCount,
                            SkippedCount = existingBatch.SkippedCount,
                            TotalOpeningDebit = existingBatch.TotalOpeningDebit,
                            TotalOpeningCredit = existingBatch.TotalOpeningCredit,
                            BalanceDifference = existingBatch.TotalOpeningDebit - existingBatch.TotalOpeningCredit
                        }
                    };
                }
            }

            if (request.Rows == null || request.Rows.Count == 0)
                return response;

            var batchOpeningDate = request.OpeningDate ?? request.OpeningAsOnDate;
            int? activeFyId = null;
            if (request.MigrationMode)
            {
                var (fy, _) = await _openingBalancePostingService.ValidateOpeningDateAsync(
                    companyId,
                    batchOpeningDate,
                    requireExplicitDate: true,
                    ct);
                activeFyId = fy?.Id;
            }
            else
            {
                activeFyId = await _context.FinancialYears
                    .AsNoTracking()
                    .Where(f => f.CompanyId == companyId && !f.IsClosed)
                    .OrderByDescending(f => f.IsCurrent)
                    .ThenByDescending(f => f.StartDate)
                    .Select(f => (int?)f.Id)
                    .FirstOrDefaultAsync(ct);
            }

            await ValidateAndFlagDuplicatesAsync(companyId, normalizedEntity, request.Rows, ct);

            decimal totalOpeningDebit = 0m;
            decimal totalOpeningCredit = 0m;

            var ownsTransaction = _context.Database.CurrentTransaction == null && _context.Database.IsRelational();
            await using var transaction = ownsTransaction
                ? await _context.Database.BeginTransactionAsync(ct)
                : null;

            try
            {
                for (int i = 0; i < request.Rows.Count; i++)
                {
                    var row = request.Rows[i];
                    var rowNo = row.OriginalRowNumber > 0
                        ? row.OriginalRowNumber
                        : (row.RowNumber > 0 ? row.RowNumber : (i + 1));
                    var savepoint = (transaction != null && !request.AtomicAllOrNothing)
                        ? $"bulk_row_{i}"
                        : null;
                    if (savepoint != null)
                        await transaction!.CreateSavepointAsync(savepoint, ct);

                    try
                    {
                        if (row.ValidationErrors.Count > 0)
                        {
                            response.SkippedCount++;
                            response.Errors.AddRange(row.ValidationErrors);
                            continue;
                        }

                        if (row.IsDuplicate)
                        {
                            response.SkippedCount++;
                            response.Errors.Add($"Row {rowNo}: {row.DuplicateReason ?? "Duplicate record"}.");
                            continue;
                        }

                        if (normalizedEntity == "Product")
                        {
                            if (string.IsNullOrWhiteSpace(row.ProductName))
                            {
                                response.SkippedCount++;
                                response.Errors.Add($"Row {rowNo}: Product Name is required.");
                                continue;
                            }
                            if (row.GstPercent < 0 || row.GstPercent > 28)
                            {
                                response.SkippedCount++;
                                response.Errors.Add($"Row {rowNo}: GST % must be between 0 and 28.");
                                continue;
                            }
                            if (row.PurchasePrice < 0 || row.SalePrice < 0 || row.ReorderLevel < 0 || row.OpeningStock < 0)
                            {
                                response.SkippedCount++;
                                response.Errors.Add($"Row {rowNo}: Prices, stock, and reorder level cannot be negative.");
                                continue;
                            }

                            var code = string.IsNullOrWhiteSpace(row.ProductCode)
                                ? $"PRD-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}"
                                : row.ProductCode.Trim();

                            await _productService.CreateProductAsync(new ProductCreateDto
                            {
                                ProductCode = code,
                                ProductName = row.ProductName.Trim(),
                                Category = row.Category.Trim(),
                                ProductGroup = row.ProductGroup.Trim(),
                                HSNCode = row.HsnCode.Trim(),
                                Unit = string.IsNullOrWhiteSpace(row.Unit) ? "PCS" : row.Unit.Trim(),
                                UnitsPerBox = row.UnitsPerBox > 0 ? row.UnitsPerBox : 1,
                                VolumePerUnit = row.VolumePerUnit.Trim(),
                                GSTPercent = row.GstPercent,
                                PurchasePrice = row.PurchasePrice,
                                SalePrice = row.SalePrice,
                                MRP = row.MRP,
                                ReorderLevel = row.ReorderLevel,
                                OpeningStock = row.OpeningStock,
                                OpeningStockDate = row.OpeningDate ?? row.OpeningAsOnDate ?? batchOpeningDate,
                                Description = row.Description.Trim(),
                                IsStockItem = true
                            }, companyId);

                            response.ImportedCount++;
                        }
                        else if (normalizedEntity == "Account")
                        {
                            var accName = (!string.IsNullOrWhiteSpace(row.AccountName) ? row.AccountName : row.PartyName).Trim();
                            if (string.IsNullOrWhiteSpace(accName))
                            {
                                response.SkippedCount++;
                                response.Errors.Add($"Row {rowNo}: Account Name is required.");
                                continue;
                            }

                            var groupName = row.AccountGroup.Trim();
                            var matchedGroup = await _context.AccountGroups
                                .IgnoreQueryFilters()
                                .AsNoTracking()
                                .FirstOrDefaultAsync(g => g.CompanyId == companyId && g.GroupName.ToLower() == groupName.ToLower(), ct);

                            var nature = DeriveAccountNature(groupName, matchedGroup?.Nature);
                            var rowOpeningDate = row.OpeningDate ?? row.OpeningAsOnDate ?? batchOpeningDate;
                            if (request.MigrationMode && row.OpeningBalance != 0m)
                            {
                                await _openingBalancePostingService.ValidateOpeningDateAsync(
                                    companyId,
                                    rowOpeningDate,
                                    requireExplicitDate: true,
                                    ct);
                            }

                            var normalizedOb = _openingBalancePostingService.NormalizeOpeningBalance(
                                row.OpeningBalance,
                                string.IsNullOrWhiteSpace(row.OpeningBalanceType) ? null : row.OpeningBalanceType,
                                nature);

                            var account = new Account
                            {
                                CompanyId = companyId,
                                AccountCode = row.AccountCode.Trim(),
                                AccountName = accName,
                                AccountGroup = matchedGroup?.GroupName ?? groupName,
                                Nature = nature,
                                OpeningBalance = normalizedOb.Amount,
                                OpeningBalanceType = normalizedOb.DrCr,
                                IsActive = true,
                                CreatedAt = DateTime.UtcNow,
                                CreatedBy = username
                            };

                            await _accountService.CreateAccountAsync(account, rowOpeningDate);

                            // MirrorGlAccountToParty: ensure Account (GL) import appears immediately in Account Master
                            if (!await _context.Parties.IgnoreQueryFilters().AnyAsync(p => p.CompanyId == companyId && p.AccountId == account.Id, ct))
                            {
                                _context.Parties.Add(new Party
                                {
                                    CompanyId = companyId,
                                    AccountId = account.Id,
                                    PartyName = account.AccountName,
                                    PartyType = "Account",
                                    AccountGroup = account.AccountGroup,
                                    OpeningBalance = account.OpeningBalance,
                                    OpeningBalanceType = account.OpeningBalanceType,
                                    RegistrationType = CheckBook.Domain.Taxation.RegistrationType.Unregistered,
                                    IsActive = true,
                                    CreatedAt = DateTime.UtcNow,
                                    CreatedBy = username
                                });
                                await _context.SaveChangesAsync(ct);
                            }

                            if (normalizedOb.Amount > 0m)
                            {
                                if (normalizedOb.IsDebit) totalOpeningDebit += normalizedOb.Amount;
                                else totalOpeningCredit += normalizedOb.Amount;
                            }

                            response.ImportedCount++;
                        }
                        else
                        {
                            if (string.IsNullOrWhiteSpace(row.PartyName))
                            {
                                response.SkippedCount++;
                                response.Errors.Add($"Row {rowNo}: Party Name is required.");
                                continue;
                            }

                            var gstin = row.Gstin.Trim().ToUpperInvariant();
                            if (!string.IsNullOrEmpty(gstin) && !GstinRegex.IsMatch(gstin))
                            {
                                response.SkippedCount++;
                                response.Errors.Add($"Row {rowNo}: Invalid GSTIN '{gstin}'.");
                                continue;
                            }
                            if (row.CreditDays < 0)
                            {
                                response.SkippedCount++;
                                response.Errors.Add($"Row {rowNo}: Credit days cannot be negative.");
                                continue;
                            }

                            bool isSupplier = normalizedEntity == "Supplier";
                            var partyNature = isSupplier ? AccountNature.Credit : AccountNature.Debit;
                            var rowOpeningDate = row.OpeningDate ?? row.OpeningAsOnDate ?? batchOpeningDate;
                            if (request.MigrationMode && row.OpeningBalance != 0m)
                            {
                                await _openingBalancePostingService.ValidateOpeningDateAsync(
                                    companyId,
                                    rowOpeningDate,
                                    requireExplicitDate: true,
                                    ct);
                            }

                            string? explicitType = !string.IsNullOrWhiteSpace(row.OpeningBalanceType)
                                ? row.OpeningBalanceType
                                : (row.OpeningBalance == 0m
                                    ? null
                                    : (isSupplier
                                        ? (row.OpeningBalance < 0m ? "Dr" : "Cr")
                                        : (row.OpeningBalance < 0m ? "Cr" : "Dr")));

                            var normalizedOb = _openingBalancePostingService.NormalizeOpeningBalance(
                                Math.Abs(row.OpeningBalance),
                                explicitType,
                                partyNature);

                            var regType = !string.IsNullOrWhiteSpace(row.RegistrationType) &&
                                          Enum.TryParse<RegistrationType>(row.RegistrationType.Trim(), true, out var parsedReg)
                                ? parsedReg
                                : (string.IsNullOrEmpty(gstin)
                                    ? RegistrationType.Unregistered
                                    : RegistrationType.Regular);

                            var createdParty = await _partyService.CreatePartyAsync(new PartyCreateDto
                            {
                                CompanyId = companyId,
                                PartyName = row.PartyName.Trim(),
                                PartyType = normalizedEntity,
                                ContactPerson = row.ContactPerson?.Trim() ?? string.Empty,
                                Address = row.Address?.Trim() ?? string.Empty,
                                Email = row.Email?.Trim() ?? string.Empty,
                                AccountGroup = row.AccountGroup?.Trim() ?? string.Empty,
                                CreditLimit = row.CreditLimit,
                                City = string.IsNullOrWhiteSpace(row.City) ? null : row.City.Trim(),
                                Area = row.Area?.Trim() ?? string.Empty,
                                Pincode = row.Pincode?.Trim() ?? string.Empty,
                                PAN = row.PAN?.Trim().ToUpperInvariant() ?? string.Empty,
                                MobileNo = row.MobileNo.Trim(),
                                GSTIN = gstin,
                                StateCode = row.StateCode.Trim(),
                                CreditDays = row.CreditDays,
                                OpeningBalance = normalizedOb.Amount,
                                OpeningBalanceType = normalizedOb.DrCr,
                                OpeningBalanceDate = rowOpeningDate,
                                RegistrationType = regType
                            }, username);

                            if (!string.IsNullOrWhiteSpace(row.AliasName))
                            {
                                _context.PartyAliases.Add(new PartyAlias
                                {
                                    CompanyId = companyId,
                                    PartyId = createdParty.Id,
                                    AliasName = row.AliasName.Trim(),
                                    NormalizedAlias = NormalizeAlias(row.AliasName),
                                    SourceTag = "BulkImport",
                                    CreatedAt = DateTime.UtcNow
                                });
                                await _context.SaveChangesAsync(ct);
                            }

                            if (normalizedOb.Amount > 0m)
                            {
                                if (normalizedOb.IsDebit) totalOpeningDebit += normalizedOb.Amount;
                                else totalOpeningCredit += normalizedOb.Amount;
                            }

                            response.ImportedCount++;
                        }
                    }
                    catch (Exception ex) when (ex is BusinessException || ex is ValidationException)
                    {
                        if (savepoint != null)
                            await transaction!.RollbackToSavepointAsync(savepoint, ct);
                        _context.ChangeTracker.Clear();
                        response.SkippedCount++;
                        response.Errors.Add($"Row {rowNo}: {ex.Message}");
                    }
                    catch (Exception ex)
                    {
                        if (savepoint != null)
                            await transaction!.RollbackToSavepointAsync(savepoint, ct);
                        _context.ChangeTracker.Clear();
                        response.SkippedCount++;
                        _logger?.LogWarning(ex, "BulkImport row {RowNo} failed unexpectedly for CompanyId {CompanyId}.", rowNo, companyId);
                        response.Errors.Add($"Row {rowNo}: Row failed validation or database constraint.");
                    }
                }

                if (request.AtomicAllOrNothing && response.Errors.Count > 0)
                    throw new ValidationException(string.Join("; ", response.Errors));

                var batch = new ImportBatch
                {
                    CompanyId = companyId,
                    FinancialYearId = activeFyId,
                    EntityType = normalizedEntity,
                    FileName = request.FileName ?? string.Empty,
                    FileHash = request.FileHash ?? string.Empty,
                    IdempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey) ? null : request.IdempotencyKey.Trim(),
                    OpeningDate = batchOpeningDate,
                    MigrationMode = request.MigrationMode,
                    AtomicAllOrNothing = request.AtomicAllOrNothing,
                    TotalRows = request.Rows.Count,
                    ImportedCount = response.ImportedCount,
                    SkippedCount = response.SkippedCount,
                    ErrorCount = response.Errors.Count,
                    TotalOpeningDebit = totalOpeningDebit,
                    TotalOpeningCredit = totalOpeningCredit,
                    Status = "Committed",
                    CreatedBy = username,
                    CreatedAt = DateTime.UtcNow
                };
                _context.ImportBatches.Add(batch);

                _context.AuditLogs.Add(new AuditLog
                {
                    CompanyId = companyId,
                    Username = username,
                    ActorId = username,
                    ActorType = ActorType.User,
                    Action = "ImportCommitted",
                    EntityType = normalizedEntity,
                    EntityId = companyId,
                    NewValues = JsonSerializer.Serialize(new
                    {
                        importType = normalizedEntity,
                        importedCount = response.ImportedCount,
                        skippedCount = response.SkippedCount,
                        errorsCount = response.Errors.Count,
                        totalOpeningDebit,
                        totalOpeningCredit
                    }),
                    Timestamp = DateTime.UtcNow
                });
                await _context.SaveChangesAsync(ct);

                if (transaction != null)
                    await transaction.CommitAsync(ct);

                response.ReconciliationSummary = new BulkImportReconciliationSummaryDto
                {
                    BatchId = batch.Id,
                    ImportedCount = response.ImportedCount,
                    SkippedCount = response.SkippedCount,
                    TotalOpeningDebit = totalOpeningDebit,
                    TotalOpeningCredit = totalOpeningCredit,
                    BalanceDifference = totalOpeningDebit - totalOpeningCredit
                };

                return response;
            }
            catch
            {
                if (transaction != null)
                    await transaction.RollbackAsync(ct);
                throw;
            }
        }

        private static AccountNature DeriveAccountNature(string groupName, string? groupNature)
        {
            var nature = groupNature;
            if (string.IsNullOrWhiteSpace(nature))
            {
                nature = AccountService.MainAccountGroups
                    .FirstOrDefault(g => string.Equals(g.Name, groupName, StringComparison.OrdinalIgnoreCase))
                    .Nature;
            }

            if (string.Equals(nature, "Liability", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(nature, "Income", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(nature, "Equity", StringComparison.OrdinalIgnoreCase))
            {
                return AccountNature.Credit;
            }

            return AccountNature.Debit;
        }

        private static List<string> SplitCsvLines(string text)
        {
            var lines = new List<string>();
            var current = new StringBuilder();
            bool inQuotes = false;

            foreach (var ch in text)
            {
                if (ch == '"')
                {
                    inQuotes = !inQuotes;
                    current.Append(ch);
                }
                else if ((ch == '\n' || ch == '\r') && !inQuotes)
                {
                    if (current.Length > 0)
                    {
                        lines.Add(current.ToString());
                        current.Clear();
                    }
                }
                else
                {
                    current.Append(ch);
                }
            }

            if (current.Length > 0)
                lines.Add(current.ToString());

            return lines;
        }

        private static List<string> ParseCsvRow(string line)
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
                    else
                    {
                        inQuotes = !inQuotes;
                    }
                }
                else if (ch == ',' && !inQuotes)
                {
                    cells.Add(current.ToString());
                    current.Clear();
                }
                else
                {
                    current.Append(ch);
                }
            }

            cells.Add(current.ToString());
            return cells;
        }
    }
}
