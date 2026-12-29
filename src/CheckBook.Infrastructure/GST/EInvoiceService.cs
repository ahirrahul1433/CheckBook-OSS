using CheckBook.Application.GST.DTOs;
using CheckBook.Application.GST.Interfaces;
using CheckBook.Domain.Audit;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.GST
{
    public class EInvoiceService(
        ApplicationDbContext context,
        IEInvoiceProvider eInvoiceProvider) : IEInvoiceService
    {
        private readonly ApplicationDbContext _context = context;
        private readonly IEInvoiceProvider _eInvoiceProvider = eInvoiceProvider;

        public async Task<EInvoiceResponseDto> GenerateEInvoiceAsync(
            int companyId,
            int invoiceId,
            string username,
            CancellationToken ct = default)
        {
            var invoice = await _context.Invoices
                .Include(i => i.Company)
                .Include(i => i.Party)
                .Include(i => i.Items!).ThenInclude(it => it.Product)
                .FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == companyId, ct);

            if (invoice == null)
                throw new KeyNotFoundException($"Invoice #{invoiceId} not found.");
            if (invoice.IsCancelled)
                throw new ValidationException("Cannot generate e-Invoice for a cancelled invoice.");
            if (!string.Equals(invoice.InvoiceType, "Sales", StringComparison.OrdinalIgnoreCase))
                throw new ValidationException("e-Invoice (IRN) can only be generated for Sales invoices.");

            var buyerGstin = invoice.Party?.GSTIN?.Trim() ?? string.Empty;
            if (!invoice.IsExportLut && string.IsNullOrWhiteSpace(buyerGstin))
                throw new ValidationException("e-Invoice IRN requires a B2B recipient with a valid GSTIN (or Export LUT).");

            if (string.Equals(invoice.EInvoiceStatus, "Generated", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(invoice.Irn))
            {
                bool existingSandbox = _eInvoiceProvider.IsSandbox || IsSandboxQrPayload(invoice.SignedQrCode);
                return new EInvoiceResponseDto
                {
                    InvoiceId = invoice.Id,
                    InvoiceNo = invoice.InvoiceNo,
                    Irn = invoice.Irn,
                    AckNo = invoice.AckNo ?? string.Empty,
                    AckDate = invoice.AckDate,
                    SignedQrCode = invoice.SignedQrCode ?? string.Empty,
                    EInvoiceStatus = invoice.EInvoiceStatus ?? "Generated",
                    IsSandbox = existingSandbox,
                    SandboxNotice = existingSandbox ? SandboxEInvoiceProvider.DefaultSandboxNotice : null
                };
            }

            var sellerGstin = RequireNonEmpty(invoice.Company?.GSTNo, "Company.GSTNo (SellerGstin)");
            var sellerLegalName = RequireNonEmpty(invoice.Company?.CompanyName, "Company.CompanyName (SellerLegalName)");
            var sellerAddress = RequireNonEmpty(invoice.Company?.Address, "Company.Address (SellerAddress)");
            var sellerLocation = RequireNonEmpty(invoice.Company?.City, "Company.City (SellerLocation)");
            var sellerStateCode = ValidateTwoDigitStateCode(
                invoice.Company?.StateCode,
                "Company.StateCode (SellerStateCode)");
            var sellerPincode = ValidateSixDigitPincode(
                invoice.Company?.PinCode,
                "Company.PinCode (SellerPincode)");

            var buyerStateCodeRaw = invoice.Party?.StateCode?.Trim();
            string buyerStateCode;
            if (invoice.IsExportLut)
            {
                if (string.IsNullOrWhiteSpace(buyerStateCodeRaw))
                    throw new ValidationException("Party.StateCode (BuyerStateCode) is required for e-Invoice generation (use '96' for foreign export buyers).");
                buyerStateCode = ValidateTwoDigitStateCode(buyerStateCodeRaw, "Party.StateCode (BuyerStateCode)");
            }
            else
            {
                buyerStateCode = ValidateTwoDigitStateCode(buyerStateCodeRaw, "Party.StateCode (BuyerStateCode)");
            }

            string buyerPincode;
            if (invoice.IsExportLut)
            {
                var rawPin = invoice.Party?.Pincode?.Trim();
                if (!string.IsNullOrWhiteSpace(rawPin))
                {
                    buyerPincode = ValidateSixDigitPincode(rawPin, "Party.Pincode (BuyerPincode)");
                }
                else
                {
                    buyerPincode = string.Empty;
                }
            }
            else
            {
                buyerPincode = ValidateSixDigitPincode(invoice.Party?.Pincode, "Party.Pincode (BuyerPincode)");
            }

            var rawPos = string.IsNullOrWhiteSpace(invoice.PlaceOfSupply)
                ? buyerStateCode
                : invoice.PlaceOfSupply.Trim();
            var placeOfSupply = ValidateTwoDigitStateCode(rawPos, "Invoice.PlaceOfSupply");

            var items = invoice.Items?.ToList() ?? [];
            var request = new EInvoiceGenerationRequest
            {
                CompanyId = companyId,
                InvoiceId = invoice.Id,
                InvoiceNo = invoice.InvoiceNo,
                InvoiceDate = invoice.InvoiceDate,
                SupplyType = invoice.IsExportLut ? "EXPWOP" : "B2B",
                IsReverseCharge = invoice.IsReverseCharge,
                IsExportLut = invoice.IsExportLut,
                SellerGstin = sellerGstin,
                SellerLegalName = sellerLegalName,
                SellerAddress = sellerAddress,
                SellerLocation = sellerLocation,
                SellerPincode = sellerPincode,
                SellerStateCode = sellerStateCode,
                BuyerGstin = string.IsNullOrWhiteSpace(buyerGstin) ? "URP" : buyerGstin,
                BuyerLegalName = invoice.Party?.PartyName ?? string.Empty,
                BuyerAddress = invoice.Party?.Address ?? string.Empty,
                BuyerLocation = invoice.Party?.City ?? string.Empty,
                BuyerPincode = buyerPincode,
                BuyerStateCode = buyerStateCode,
                PlaceOfSupply = placeOfSupply,
                TotalTaxableValue = items.Sum(x => x.TaxableAmount),
                TotalCgst = invoice.CGSTAmount,
                TotalSgst = invoice.SGSTAmount,
                TotalIgst = invoice.IGSTAmount,
                TotalCess = invoice.CessAmount,
                TotalOtherCharges = invoice.AdditionalChargesTotal,
                TotalInvoiceValue = invoice.NetAmount,
                Items = items.Select((it, idx) => new EInvoiceItemRequest
                {
                    SlNo = idx + 1,
                    ProductName = it.Product?.ProductName ?? "Goods",
                    HsnCode = it.Product?.HSNCode ?? string.Empty,
                    Quantity = it.Quantity,
                    Unit = it.Product?.Unit ?? "NOS",
                    UnitPrice = it.Rate,
                    Discount = it.Discount,
                    TaxableValue = it.TaxableAmount,
                    GstRate = it.GSTPercent,
                    CgstAmount = it.CGSTAmount,
                    SgstAmount = it.SGSTAmount,
                    IgstAmount = it.IGSTAmount,
                    CessRate = it.CessPercent,
                    CessAmount = it.CessAmount,
                    TotalItemValue = it.Amount
                }).ToList()
            };

            var generated = await _eInvoiceProvider.GenerateIrnAsync(request, ct);

            invoice.Irn = generated.Irn;
            invoice.AckNo = generated.AckNo;
            invoice.AckDate = generated.AckDate;
            invoice.SignedQrCode = generated.SignedQrCode;
            invoice.EInvoiceStatus = "Generated";
            invoice.UpdatedAt = DateTime.UtcNow;
            invoice.UpdatedBy = username;

            await _context.SaveChangesAsync(ct);

            bool isSandbox = generated.IsSandbox || _eInvoiceProvider.IsSandbox;
            return new EInvoiceResponseDto
            {
                InvoiceId = invoice.Id,
                InvoiceNo = invoice.InvoiceNo,
                Irn = invoice.Irn,
                AckNo = invoice.AckNo,
                AckDate = invoice.AckDate,
                SignedQrCode = invoice.SignedQrCode,
                EInvoiceStatus = invoice.EInvoiceStatus,
                PayloadJson = generated.RawPayloadJson,
                IsSandbox = isSandbox,
                SandboxNotice = !string.IsNullOrWhiteSpace(generated.SandboxNotice)
                    ? generated.SandboxNotice
                    : (isSandbox ? SandboxEInvoiceProvider.DefaultSandboxNotice : null)
            };
        }

        public async Task<EInvoiceResponseDto> CancelEInvoiceAsync(
            int companyId,
            int invoiceId,
            string reason,
            string username,
            CancellationToken ct = default)
        {
            var invoice = await _context.Invoices
                .FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == companyId, ct);

            if (invoice == null)
                throw new KeyNotFoundException($"Invoice #{invoiceId} not found.");
            if (string.IsNullOrWhiteSpace(invoice.Irn))
                throw new ValidationException("Cannot cancel e-Invoice because no IRN has been generated for this invoice.");

            await _eInvoiceProvider.CancelIrnAsync(invoice.Irn, string.IsNullOrWhiteSpace(reason) ? "Cancelled" : reason, ct);

            invoice.EInvoiceStatus = "Cancelled";
            invoice.UpdatedAt = DateTime.UtcNow;
            invoice.UpdatedBy = username;

            await _context.SaveChangesAsync(ct);

            bool isSandbox = _eInvoiceProvider.IsSandbox || IsSandboxQrPayload(invoice.SignedQrCode);
            return new EInvoiceResponseDto
            {
                InvoiceId = invoice.Id,
                InvoiceNo = invoice.InvoiceNo,
                Irn = invoice.Irn,
                AckNo = invoice.AckNo ?? string.Empty,
                AckDate = invoice.AckDate,
                SignedQrCode = invoice.SignedQrCode ?? string.Empty,
                EInvoiceStatus = invoice.EInvoiceStatus,
                IsSandbox = isSandbox,
                SandboxNotice = isSandbox ? SandboxEInvoiceProvider.DefaultSandboxNotice : null
            };
        }

        private static bool IsSandboxQrPayload(string? signedQrCode)
        {
            if (string.IsNullOrWhiteSpace(signedQrCode))
                return false;

            try
            {
                var parts = signedQrCode.Split('.');
                if (parts.Length >= 2)
                {
                    var hdr = DecodeBase64UrlString(parts[0]);
                    var clm = DecodeBase64UrlString(parts[1]);
                    return hdr.Contains("CHECKBOOK-SANDBOX-IRP", StringComparison.OrdinalIgnoreCase) ||
                           clm.Contains("NIC-SANDBOX", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch
            {
                // Ignore malformed tokens
            }

            return signedQrCode.Contains("SANDBOX", StringComparison.OrdinalIgnoreCase);
        }

        private static string DecodeBase64UrlString(string segment)
        {
            var s = segment.Replace('-', '+').Replace('_', '/');
            switch (s.Length % 4)
            {
                case 2: s += "=="; break;
                case 3: s += "="; break;
            }
            return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(s));
        }

        public async Task<ImsActionResponseDto> SetImsActionAsync(
            int companyId,
            int invoiceId,
            ImsActionRequestDto request,
            string username,
            CancellationToken ct = default)
        {
            var invoice = await _context.Invoices
                .FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == companyId, ct);

            if (invoice == null)
                throw new KeyNotFoundException($"Invoice #{invoiceId} not found.");
            if (invoice.IsCancelled)
                throw new ValidationException("Cannot update GST IMS action on a cancelled invoice.");
            if (!string.Equals(invoice.InvoiceType, "Purchase", StringComparison.OrdinalIgnoreCase))
                throw new ValidationException("GST IMS action is only applicable to Purchase invoices.");

            string normalized = (request.Action ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "accepted" or "accept" => "Accepted",
                "rejected" or "reject" => "Rejected",
                "pending" => "Pending",
                _ => throw new ValidationException("Invalid IMS action. Allowed values: Accepted, Rejected, Pending.")
            };

            invoice.ImsAction = normalized;
            invoice.UpdatedAt = DateTime.UtcNow;
            invoice.UpdatedBy = username;

            await _context.SaveChangesAsync(ct);

            return new ImsActionResponseDto
            {
                InvoiceId = invoice.Id,
                InvoiceNo = invoice.InvoiceNo,
                ImsAction = invoice.ImsAction,
                Remarks = request.Remarks
            };
        }

        private static string RequireNonEmpty(string? raw, string fieldName)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                throw new ValidationException(
                    $"Cannot generate e-Invoice: '{fieldName}' is required.");
            }
            return trimmed;
        }

        private static string ValidateTwoDigitStateCode(string? raw, string fieldName)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length != 2 || !trimmed.All(char.IsDigit))
            {
                throw new ValidationException(
                    $"Cannot generate e-Invoice: valid 2-digit numeric GST state code is required for '{fieldName}'.");
            }
            return trimmed;
        }

        private static string ValidateSixDigitPincode(string? raw, string fieldName)
        {
            var trimmed = raw?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length != 6 || !trimmed.All(char.IsDigit))
            {
                throw new ValidationException(
                    $"Cannot generate e-Invoice: valid 6-digit PIN code is required for '{fieldName}'.");
            }
            return trimmed;
        }
    }
}
