using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Audit;
using CheckBook.Domain.Common.Exceptions;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Persistence.Services
{
    public class PrintTemplateService(ApplicationDbContext context) : IPrintTemplateService
    {
        private readonly ApplicationDbContext _context = context;
        private const int MaxLogoBytes = 256 * 1024;
        private const int MaxSerializedTemplateBytes = 512 * 1024;
        private const int MaxElementsPerLayout = 80;

        private static readonly Regex HexColorRegex = new(@"^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

        private static readonly Dictionary<string, string> AllowedDocTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            ["SalesInvoice"] = "SalesInvoice",
            ["PurchaseInvoice"] = "PurchaseInvoice",
            ["SalesReturn"] = "SalesReturn",
            ["PurchaseReturn"] = "PurchaseReturn",
            ["PosBill"] = "PosBill",
            ["ReceiptVoucher"] = "ReceiptVoucher",
            ["PaymentVoucher"] = "PaymentVoucher",
            ["ContraVoucher"] = "ContraVoucher",
            ["JournalVoucher"] = "JournalVoucher",
        };

        private static readonly HashSet<string> AllowedElementTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "text",
            "field",
            "table",
            "logo",
            "upiQr",
            "line",
            "box",
        };

        private static readonly HashSet<string> AllowedAlignments = new(StringComparer.OrdinalIgnoreCase)
        {
            "left",
            "center",
            "right",
        };

        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        public async Task<BillPrintTemplateDto> GetTemplateAsync(int companyId)
        {
            var company = await _context.Companies
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == companyId && c.IsActive);

            if (company == null)
                throw new KeyNotFoundException("Company not found.");

            return DeserializeOrDefault(company.PrintTemplateJson);
        }

        public async Task<BillPrintTemplateDto> UpdateTemplateAsync(
            int companyId,
            BillPrintTemplateDto dto,
            string username)
        {
            var company = await _context.Companies
                .FirstOrDefaultAsync(c => c.Id == companyId && c.IsActive);

            if (company == null)
                throw new KeyNotFoundException("Company not found.");

            var normalized = ValidateAndNormalize(dto);
            var serialized = JsonSerializer.Serialize(normalized, JsonOpts);
            if (Encoding.UTF8.GetByteCount(serialized) > MaxSerializedTemplateBytes)
                throw new ValidationException("Serialized print template exceeds the 512 KB maximum limit.");

            var previousJson = company.PrintTemplateJson;

            company.PrintTemplateJson = serialized;
            company.UpdatedAt = DateTime.UtcNow;
            company.UpdatedBy = username;

            _context.AuditLogs.Add(new AuditLog
            {
                CompanyId = companyId,
                Username = string.IsNullOrWhiteSpace(username) ? "System" : username.Trim(),
                Action = "PrintTemplateUpdated",
                EntityType = "Company",
                EntityId = companyId,
                OldValues = SummarizeTemplate(DeserializeOrDefault(previousJson)),
                NewValues = SummarizeTemplate(normalized),
                Timestamp = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();
            return normalized;
        }

        public async Task<BillPrintTemplateDto> ResetTemplateAsync(int companyId, string username)
        {
            var company = await _context.Companies
                .FirstOrDefaultAsync(c => c.Id == companyId && c.IsActive);

            if (company == null)
                throw new KeyNotFoundException("Company not found.");

            var previous = DeserializeOrDefault(company.PrintTemplateJson);
            company.PrintTemplateJson = null;
            company.UpdatedAt = DateTime.UtcNow;
            company.UpdatedBy = username;

            var def = BillPrintTemplateDto.CreateDefault();
            _context.AuditLogs.Add(new AuditLog
            {
                CompanyId = companyId,
                Username = string.IsNullOrWhiteSpace(username) ? "System" : username.Trim(),
                Action = "PrintTemplateReset",
                EntityType = "Company",
                EntityId = companyId,
                OldValues = SummarizeTemplate(previous),
                NewValues = SummarizeTemplate(def),
                Timestamp = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();
            return def;
        }

        private static BillPrintTemplateDto DeserializeOrDefault(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return BillPrintTemplateDto.CreateDefault();

            try
            {
                return JsonSerializer.Deserialize<BillPrintTemplateDto>(json, JsonOpts)
                    ?? BillPrintTemplateDto.CreateDefault();
            }
            catch
            {
                return BillPrintTemplateDto.CreateDefault();
            }
        }

        private static BillPrintTemplateDto ValidateAndNormalize(BillPrintTemplateDto dto)
        {
            var paperRaw = (dto.DefaultPaperSize ?? "A5").Trim();
            string paperSize;
            if (string.Equals(paperRaw, "A4", StringComparison.OrdinalIgnoreCase))
                paperSize = "A4";
            else if (string.Equals(paperRaw, "A5", StringComparison.OrdinalIgnoreCase))
                paperSize = "A5";
            else if (string.Equals(paperRaw, "Thermal80mm", StringComparison.OrdinalIgnoreCase))
                paperSize = "Thermal80mm";
            else
                throw new ValidationException("DefaultPaperSize must be 'A4', 'A5', or 'Thermal80mm'.");

            var accentHex = (dto.AccentColorHex ?? "#1E3A8A").Trim();
            if (!HexColorRegex.IsMatch(accentHex))
                throw new ValidationException("AccentColorHex must be a valid 6-digit hex color like #1E3A8A.");

            string? cleanLogoBase64 = null;
            if (!string.IsNullOrWhiteSpace(dto.LogoBase64))
            {
                var rawLogo = dto.LogoBase64.Trim();
                const string pngPrefix = "data:image/png;base64,";
                const string jpgPrefix = "data:image/jpeg;base64,";
                const string jpgShortPrefix = "data:image/jpg;base64,";

                if (rawLogo.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    if (rawLogo.StartsWith(pngPrefix, StringComparison.OrdinalIgnoreCase))
                        rawLogo = rawLogo[pngPrefix.Length..];
                    else if (rawLogo.StartsWith(jpgPrefix, StringComparison.OrdinalIgnoreCase))
                        rawLogo = rawLogo[jpgPrefix.Length..];
                    else if (rawLogo.StartsWith(jpgShortPrefix, StringComparison.OrdinalIgnoreCase))
                        rawLogo = rawLogo[jpgShortPrefix.Length..];
                    else
                        throw new ValidationException("Logo must be a valid PNG or JPEG image.");
                }

                byte[] decoded;
                try
                {
                    decoded = Convert.FromBase64String(rawLogo);
                }
                catch (FormatException)
                {
                    throw new ValidationException("LogoBase64 is not valid base64 image data.");
                }

                if (decoded.Length == 0)
                    throw new ValidationException("Logo image cannot be empty.");
                if (decoded.Length > MaxLogoBytes)
                    throw new ValidationException("Logo image exceeds the 256 KB maximum limit.");

                bool isPng = decoded.Length >= 8 &&
                    decoded[0] == 0x89 && decoded[1] == 0x50 && decoded[2] == 0x4E && decoded[3] == 0x47;
                bool isJpeg = decoded.Length >= 3 &&
                    decoded[0] == 0xFF && decoded[1] == 0xD8 && decoded[2] == 0xFF;

                if (!isPng && !isJpeg)
                    throw new ValidationException("Logo image must be PNG or JPEG format.");

                cleanLogoBase64 = Convert.ToBase64String(decoded);
            }

            static string? CleanOpt(string? value, int maxLen, string field)
            {
                if (string.IsNullOrWhiteSpace(value)) return null;
                var trimmed = value.Trim();
                if (trimmed.Length > maxLen)
                    throw new ValidationException($"{field} exceeds maximum length of {maxLen} characters.");
                return trimmed;
            }

            static string CleanReq(string? value, string fallback, int maxLen, string field)
            {
                var trimmed = value?.Trim() ?? string.Empty;
                if (trimmed.Length > maxLen)
                    throw new ValidationException($"{field} exceeds maximum length of {maxLen} characters.");
                return trimmed.Length == 0 ? fallback : trimmed;
            }

            return new BillPrintTemplateDto
            {
                DefaultPaperSize = paperSize,
                ShowLogo = dto.ShowLogo && cleanLogoBase64 != null,
                LogoBase64 = cleanLogoBase64,
                UseCustomTitle = dto.UseCustomTitle,
                CustomTaxInvoiceTitle = CleanReq(dto.CustomTaxInvoiceTitle, "TAX INVOICE", 60, "CustomTaxInvoiceTitle"),
                CustomBillOfSupplyTitle = CleanReq(dto.CustomBillOfSupplyTitle, "BILL OF SUPPLY", 60, "CustomBillOfSupplyTitle"),
                ShowGstin = dto.ShowGstin,
                ShowPhone = dto.ShowPhone,
                ShowEmail = dto.ShowEmail,
                ShowHsn = dto.ShowHsn,
                ShowBatchNo = dto.ShowBatchNo,
                ShowExpiry = dto.ShowExpiry,
                ShowFreeQty = dto.ShowFreeQty,
                ShowDiscount = dto.ShowDiscount,
                ShowMrp = dto.ShowMrp,
                ShowCess = dto.ShowCess,
                ShowPreviousBalance = dto.ShowPreviousBalance,
                ShowUpiQr = dto.ShowUpiQr,
                ShowBankDetails = dto.ShowBankDetails,
                BankName = CleanOpt(dto.BankName, 120, "BankName"),
                BankAccountNo = CleanOpt(dto.BankAccountNo, 40, "BankAccountNo"),
                BankIfsc = CleanOpt(dto.BankIfsc, 20, "BankIfsc"),
                BankBranch = CleanOpt(dto.BankBranch, 120, "BankBranch"),
                ShowAuthorizedSignatory = dto.ShowAuthorizedSignatory,
                SignatoryLabel = CleanReq(dto.SignatoryLabel, "Authorised Signatory", 80, "SignatoryLabel"),
                ShowAmountInWords = dto.ShowAmountInWords,
                HeaderNote = CleanOpt(dto.HeaderNote, 500, "HeaderNote"),
                FooterNote = CleanOpt(dto.FooterNote, 500, "FooterNote"),
                TermsAndConditions = CleanOpt(dto.TermsAndConditions, 2000, "TermsAndConditions"),
                AccentColorHex = accentHex.ToUpperInvariant(),
                CanvasLayouts = NormalizeCanvasLayouts(dto.CanvasLayouts)
            };
        }

        private static Dictionary<string, CanvasPrintLayoutDto>? NormalizeCanvasLayouts(
            Dictionary<string, CanvasPrintLayoutDto>? rawLayouts)
        {
            if (rawLayouts == null || rawLayouts.Count == 0)
                return null;

            var result = new Dictionary<string, CanvasPrintLayoutDto>(StringComparer.Ordinal);
            foreach (var kvp in rawLayouts)
            {
                if (string.IsNullOrWhiteSpace(kvp.Key) || !AllowedDocTypes.TryGetValue(kvp.Key.Trim(), out var canonicalKey))
                    throw new ValidationException($"Unsupported canvas layout document type '{kvp.Key}'.");

                var raw = kvp.Value ?? throw new ValidationException($"Canvas layout '{canonicalKey}' cannot be null.");

                var rawDocType = string.IsNullOrWhiteSpace(raw.DocType) ? canonicalKey : raw.DocType.Trim();
                if (!AllowedDocTypes.TryGetValue(rawDocType, out var canonicalLayoutDocType))
                    throw new ValidationException($"Unsupported canvas DocType '{raw.DocType}'.");
                if (!string.Equals(canonicalKey, canonicalLayoutDocType, StringComparison.Ordinal))
                    throw new ValidationException($"Canvas layout key '{canonicalKey}' does not match DocType '{canonicalLayoutDocType}'.");

                var paperRaw = (raw.PaperSize ?? "A4").Trim();
                string paperSize;
                if (string.Equals(paperRaw, "A4", StringComparison.OrdinalIgnoreCase))
                    paperSize = "A4";
                else if (string.Equals(paperRaw, "A5", StringComparison.OrdinalIgnoreCase))
                    paperSize = "A5";
                else if (string.Equals(paperRaw, "Thermal80mm", StringComparison.OrdinalIgnoreCase))
                    paperSize = "Thermal80mm";
                else
                    throw new ValidationException($"Canvas layout '{canonicalKey}' PaperSize must be 'A4', 'A5', or 'Thermal80mm'.");

                if (!double.IsFinite(raw.MarginMm) || raw.MarginMm < 0 || raw.MarginMm > 50)
                    throw new ValidationException($"Canvas layout '{canonicalKey}' MarginMm must be between 0 and 50.");
                if (!double.IsFinite(raw.GridSizeMm) || raw.GridSizeMm < 0.5 || raw.GridSizeMm > 25)
                    throw new ValidationException($"Canvas layout '{canonicalKey}' GridSizeMm must be between 0.5 and 25.");

                var rawElements = raw.Elements ?? [];
                if (rawElements.Count > MaxElementsPerLayout)
                    throw new ValidationException($"Canvas layout '{canonicalKey}' cannot exceed {MaxElementsPerLayout} elements.");

                var elements = new List<CanvasElementDto>(rawElements.Count);
                foreach (var el in rawElements)
                {
                    if (el == null)
                        throw new ValidationException($"Canvas layout '{canonicalKey}' contains a null element.");

                    var type = (el.Type ?? string.Empty).Trim();
                    if (!AllowedElementTypes.TryGetValue(type, out var canonicalType))
                        throw new ValidationException($"Unsupported canvas element type '{el.Type}'.");
                    canonicalType = canonicalType switch
                    {
                        var s when s.Equals("upiQr", StringComparison.OrdinalIgnoreCase) => "upiQr",
                        _ => canonicalType.ToLowerInvariant()
                    };

                    var align = (el.Align ?? "left").Trim().ToLowerInvariant();
                    if (!AllowedAlignments.Contains(align))
                        throw new ValidationException($"Unsupported canvas element alignment '{el.Align}'.");

                    if (!double.IsFinite(el.XMm) || el.XMm < 0 || el.XMm > 400 ||
                        !double.IsFinite(el.YMm) || el.YMm < 0 || el.YMm > 400)
                        throw new ValidationException("Canvas element coordinates XMm/YMm must be finite numbers between 0 and 400 mm.");

                    if (!double.IsFinite(el.WMm) || el.WMm < 0.5 || el.WMm > 400 ||
                        !double.IsFinite(el.HMm) || el.HMm < 0.5 || el.HMm > 400)
                        throw new ValidationException("Canvas element dimensions WMm/HMm must be finite numbers between 0.5 and 400 mm.");

                    if (!double.IsFinite(el.FontSizePt) || el.FontSizePt < 5 || el.FontSizePt > 48)
                        throw new ValidationException("Canvas element FontSizePt must be between 5 and 48.");

                    if (!double.IsFinite(el.BorderWidthPt) || el.BorderWidthPt < 0 || el.BorderWidthPt > 12)
                        throw new ValidationException("Canvas element BorderWidthPt must be between 0 and 12.");

                    var colorHex = NormalizeHexColor(el.ColorHex, "#111827", "ColorHex");
                    var bgColorHex = NormalizeOptionalHexColor(el.BgColorHex, "BgColorHex");
                    var borderColorHex = NormalizeOptionalHexColor(el.BorderColorHex, "BorderColorHex");

                    var id = string.IsNullOrWhiteSpace(el.Id)
                        ? Guid.NewGuid().ToString("N")[..12]
                        : el.Id.Trim();
                    if (id.Length > 80)
                        throw new ValidationException("Canvas element Id exceeds 80 characters.");

                    var label = (el.Label ?? string.Empty).Trim();
                    if (label.Length > 100)
                        throw new ValidationException("Canvas element Label exceeds 100 characters.");

                    var fieldKey = string.IsNullOrWhiteSpace(el.FieldKey) ? null : el.FieldKey.Trim();
                    if (fieldKey is { Length: > 80 })
                        throw new ValidationException("Canvas element FieldKey exceeds 80 characters.");

                    var staticText = string.IsNullOrWhiteSpace(el.StaticText) ? null : el.StaticText.Trim();
                    if (staticText is { Length: > 2000 })
                        throw new ValidationException("Canvas element StaticText exceeds 2000 characters.");

                    List<CanvasTableColumnDto>? cols = null;
                    if (el.TableColumns != null)
                    {
                        if (el.TableColumns.Count > 20)
                            throw new ValidationException("Canvas table element cannot exceed 20 columns.");
                        cols = new List<CanvasTableColumnDto>(el.TableColumns.Count);
                        foreach (var col in el.TableColumns)
                        {
                            if (col == null || string.IsNullOrWhiteSpace(col.Key))
                                throw new ValidationException("Canvas table column Key is required.");
                            var cKey = col.Key.Trim();
                            var cLabel = (col.Label ?? cKey).Trim();
                            if (cKey.Length > 40 || cLabel.Length > 60)
                                throw new ValidationException("Canvas table column key or label is too long.");
                            if (!double.IsFinite(col.WidthWeight) || col.WidthWeight < 0.2 || col.WidthWeight > 20)
                                throw new ValidationException("Canvas table column WidthWeight must be between 0.2 and 20.");
                            var cAlign = (col.Align ?? "left").Trim().ToLowerInvariant();
                            if (!AllowedAlignments.Contains(cAlign))
                                throw new ValidationException($"Unsupported table column alignment '{col.Align}'.");

                            cols.Add(new CanvasTableColumnDto
                            {
                                Key = cKey,
                                Label = cLabel,
                                WidthWeight = col.WidthWeight,
                                Visible = col.Visible,
                                Align = cAlign
                            });
                        }
                    }

                    // Unbypassable mandatory GST visibility guard
                    var effectiveVisible = el.LockedMandatoryGst || el.Visible;

                    elements.Add(new CanvasElementDto
                    {
                        Id = id,
                        Type = canonicalType,
                        Label = label,
                        FieldKey = fieldKey,
                        StaticText = staticText,
                        XMm = Math.Round(el.XMm, 2),
                        YMm = Math.Round(el.YMm, 2),
                        WMm = Math.Round(el.WMm, 2),
                        HMm = Math.Round(el.HMm, 2),
                        FontSizePt = Math.Round(el.FontSizePt, 2),
                        IsBold = el.IsBold,
                        IsItalic = el.IsItalic,
                        Align = align,
                        ColorHex = colorHex,
                        BgColorHex = bgColorHex,
                        BorderWidthPt = Math.Round(el.BorderWidthPt, 2),
                        BorderColorHex = borderColorHex,
                        Visible = effectiveVisible,
                        LockedMandatoryGst = el.LockedMandatoryGst,
                        TableColumns = cols
                    });
                }

                result[canonicalKey] = new CanvasPrintLayoutDto
                {
                    DocType = canonicalKey,
                    UseCustomCanvas = raw.UseCustomCanvas,
                    PaperSize = paperSize,
                    MarginMm = Math.Round(raw.MarginMm, 2),
                    GridSizeMm = Math.Round(raw.GridSizeMm, 2),
                    SnapToGrid = raw.SnapToGrid,
                    Elements = elements
                };
            }

            return result;
        }

        private static string NormalizeHexColor(string? value, string fallback, string fieldName)
        {
            var trimmed = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
            if (!HexColorRegex.IsMatch(trimmed))
                throw new ValidationException($"{fieldName} must be a valid 6-digit hex color like #111827.");
            return trimmed.ToUpperInvariant();
        }

        private static string? NormalizeOptionalHexColor(string? value, string fieldName)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var trimmed = value.Trim();
            if (!HexColorRegex.IsMatch(trimmed))
                throw new ValidationException($"{fieldName} must be a valid 6-digit hex color like #E5E7EB.");
            return trimmed.ToUpperInvariant();
        }

        private static string SummarizeTemplate(BillPrintTemplateDto t) => JsonSerializer.Serialize(new
        {
            t.DefaultPaperSize,
            t.ShowLogo,
            HasLogo = !string.IsNullOrEmpty(t.LogoBase64),
            LogoChars = t.LogoBase64?.Length ?? 0,
            t.UseCustomTitle,
            t.CustomTaxInvoiceTitle,
            t.CustomBillOfSupplyTitle,
            t.AccentColorHex,
            t.ShowPreviousBalance,
            t.ShowUpiQr,
            t.ShowBankDetails,
            t.ShowHsn,
            t.ShowBatchNo,
            t.ShowExpiry,
            t.ShowDiscount,
            CanvasLayoutCount = t.CanvasLayouts?.Count ?? 0,
            ActiveCanvasDocTypes = t.CanvasLayouts?.Values
                .Where(c => c.UseCustomCanvas)
                .Select(c => c.DocType)
                .ToArray() ?? []
        });
    }
}
