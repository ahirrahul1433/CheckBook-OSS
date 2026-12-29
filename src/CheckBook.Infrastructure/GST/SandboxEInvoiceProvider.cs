using CheckBook.Application.GST.DTOs;
using CheckBook.Application.GST.Interfaces;
using CheckBook.Domain.Common.Exceptions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.GST
{
    /// <summary>
    /// Sandbox NIC e-Invoice Schema v1.1 provider generating deterministic SHA-256 IRNs, AckNos, and signed QR payloads.
    /// </summary>
    public class SandboxEInvoiceProvider : IEInvoiceProvider
    {
        public const string DefaultSandboxNotice = "SANDBOX — Simulation only, NOT a valid NIC IRN";

        private readonly IConfiguration? _configuration;
        private readonly IHostEnvironment? _hostEnvironment;

        public SandboxEInvoiceProvider()
        {
        }

        [ActivatorUtilitiesConstructor]
        public SandboxEInvoiceProvider(IConfiguration configuration, IHostEnvironment hostEnvironment)
        {
            _configuration = configuration;
            _hostEnvironment = hostEnvironment;
        }

        public bool IsSandbox => true;

        private void EnsureSandboxAllowed()
        {
            if (_hostEnvironment == null)
                return;

            if (_hostEnvironment.IsDevelopment() || _hostEnvironment.IsEnvironment("Testing"))
                return;

            bool allowInProduction = _configuration?.GetValue<bool>("EInvoice:AllowSandboxInProduction") ?? false;
            if (!allowInProduction)
            {
                throw new BusinessException(
                    "Sandbox e-Invoice IRN generation is disabled in Production. Configure a licensed NIC/GSP provider or set EInvoice:AllowSandboxInProduction=true for demo use.",
                    "EINVOICE_SANDBOX_DISABLED",
                    403);
            }
        }

        public Task<EInvoiceGenerationResult> GenerateIrnAsync(EInvoiceGenerationRequest request, CancellationToken ct = default)
        {
            EnsureSandboxAllowed();
            string sellerGstin = (request.SellerGstin ?? string.Empty).Trim().ToUpperInvariant();
            string buyerGstin = (request.BuyerGstin ?? string.Empty).Trim().ToUpperInvariant();
            string docDateStr = request.InvoiceDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

            // Standard NIC IRP FY format: e.g. 2026-27
            int fyStartYear = request.InvoiceDate.Month >= 4 ? request.InvoiceDate.Year : request.InvoiceDate.Year - 1;
            string fyLabel = $"{fyStartYear}-{(fyStartYear + 1) % 100:D2}";

            // Standard NIC schema v1.1 payload
            var nicPayload = new
            {
                Version = "1.1",
                TranDtls = new
                {
                    TaxSch = "GST",
                    SupTyp = request.IsExportLut ? "EXPWOP" : (string.IsNullOrWhiteSpace(request.SupplyType) ? "B2B" : request.SupplyType),
                    RegRev = request.IsReverseCharge ? "Y" : "N",
                    IgstOnIntra = "N"
                },
                DocDtls = new
                {
                    Typ = "INV",
                    No = request.InvoiceNo,
                    Dt = docDateStr
                },
                SellerDtls = new
                {
                    Gstin = sellerGstin,
                    LglNm = request.SellerLegalName,
                    Addr1 = string.IsNullOrWhiteSpace(request.SellerAddress) ? "India" : request.SellerAddress,
                    Loc = string.IsNullOrWhiteSpace(request.SellerLocation) ? "City" : request.SellerLocation,
                    Pin = ParseRequiredPin(request.SellerPincode, "SellerPincode"),
                    Stcd = !string.IsNullOrWhiteSpace(request.SellerStateCode)
                        ? request.SellerStateCode.Trim()
                        : throw new InvalidOperationException("Cannot generate e-Invoice payload: SellerStateCode is required.")
                },
                BuyerDtls = new
                {
                    Gstin = buyerGstin,
                    LglNm = request.BuyerLegalName,
                    Pos = !string.IsNullOrWhiteSpace(request.PlaceOfSupply)
                        ? request.PlaceOfSupply.Trim()
                        : (!string.IsNullOrWhiteSpace(request.BuyerStateCode)
                            ? request.BuyerStateCode.Trim()
                            : throw new InvalidOperationException("Cannot generate e-Invoice payload: PlaceOfSupply is required.")),
                    Addr1 = string.IsNullOrWhiteSpace(request.BuyerAddress) ? "India" : request.BuyerAddress,
                    Loc = string.IsNullOrWhiteSpace(request.BuyerLocation) ? "City" : request.BuyerLocation,
                    Pin = request.IsExportLut && string.IsNullOrWhiteSpace(request.BuyerPincode)
                        ? (int?)null
                        : ParseRequiredPin(request.BuyerPincode, "BuyerPincode"),
                    Stcd = !string.IsNullOrWhiteSpace(request.BuyerStateCode)
                        ? request.BuyerStateCode.Trim()
                        : throw new InvalidOperationException("Cannot generate e-Invoice payload: BuyerStateCode is required.")
                },
                ItemList = request.Items.Select(it => new
                {
                    SlNo = it.SlNo.ToString(CultureInfo.InvariantCulture),
                    PrdDesc = it.ProductName,
                    IsServc = "N",
                    HsnCd = string.IsNullOrWhiteSpace(it.HsnCode) ? "0000" : it.HsnCode,
                    Qty = Math.Round(it.Quantity, 2),
                    Unit = string.IsNullOrWhiteSpace(it.Unit) ? "NOS" : it.Unit.ToUpperInvariant(),
                    UnitPrice = Math.Round(it.UnitPrice, 2),
                    TotAmt = Math.Round(it.Quantity * it.UnitPrice, 2),
                    Discount = Math.Round(it.Discount, 2),
                    AssAmt = Math.Round(it.TaxableValue, 2),
                    GstRt = Math.Round(it.GstRate, 2),
                    IgstAmt = Math.Round(it.IgstAmount, 2),
                    CgstAmt = Math.Round(it.CgstAmount, 2),
                    SgstAmt = Math.Round(it.SgstAmount, 2),
                    CesRt = Math.Round(it.CessRate, 2),
                    CesAmt = Math.Round(it.CessAmount, 2),
                    TotItemVal = Math.Round(it.TotalItemValue, 2)
                }).ToList(),
                ValDtls = new
                {
                    AssVal = Math.Round(request.TotalTaxableValue, 2),
                    CgstVal = Math.Round(request.TotalCgst, 2),
                    SgstVal = Math.Round(request.TotalSgst, 2),
                    IgstVal = Math.Round(request.TotalIgst, 2),
                    CesVal = Math.Round(request.TotalCess, 2),
                    OthChrg = Math.Round(request.TotalOtherCharges, 2),
                    TotInvVal = Math.Round(request.TotalInvoiceValue, 2)
                }
            };

            string rawJson = JsonSerializer.Serialize(nicPayload, new JsonSerializerOptions { WriteIndented = true });

            // Deterministic 64-char SHA-256 hex IRN per NIC specification (SellerGstin + FY + DocType + DocNo)
            string irnSeed = $"{sellerGstin}|{fyLabel}|INV|{request.InvoiceNo}";
            byte[] irnHash = SHA256.HashData(Encoding.UTF8.GetBytes(irnSeed));
            string irn = Convert.ToHexString(irnHash).ToLowerInvariant();

            // Deterministic 15-digit numeric AckNo
            ulong ackSuffix = BitConverter.ToUInt64(irnHash, 0) % 1_000_000_000_000UL;
            string ackNo = $"112{ackSuffix:D12}";
            DateTime ackDate = DateTime.UtcNow;

            string mainHsn = request.Items.FirstOrDefault()?.HsnCode ?? "0000";
            if (string.IsNullOrWhiteSpace(mainHsn)) mainHsn = "0000";

            // Signed QR data payload following NIC JWT header.payload.signature structure
            var qrHeaderObj = new { typ = "JWT", alg = "RS256", kid = "CHECKBOOK-SANDBOX-IRP" };
            var qrClaimsObj = new
            {
                iss = "NIC-SANDBOX",
                data = JsonSerializer.Serialize(new
                {
                    SellerGstin = sellerGstin,
                    BuyerGstin = buyerGstin,
                    DocNo = request.InvoiceNo,
                    DocTyp = "INV",
                    DocDt = docDateStr,
                    TotInvVal = Math.Round(request.TotalInvoiceValue, 2),
                    ItemCnt = request.Items.Count,
                    MainHsnCode = mainHsn,
                    Irn = irn,
                    IrnDt = ackDate.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                })
            };

            string hdrB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(qrHeaderObj)));
            string clmB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(qrClaimsObj)));
            byte[] sigBytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{hdrB64}.{clmB64}"));
            string sigB64 = Base64UrlEncode(sigBytes);
            string signedQr = $"{hdrB64}.{clmB64}.{sigB64}";

            return Task.FromResult(new EInvoiceGenerationResult
            {
                Irn = irn,
                AckNo = ackNo,
                AckDate = ackDate,
                SignedQrCode = signedQr,
                RawPayloadJson = rawJson,
                IsSandbox = true,
                SandboxNotice = DefaultSandboxNotice
            });
        }

        public Task<EInvoiceCancelResult> CancelIrnAsync(string irn, string reason, CancellationToken ct = default)
        {
            EnsureSandboxAllowed();
            return Task.FromResult(new EInvoiceCancelResult
            {
                Irn = irn,
                CancelledDate = DateTime.UtcNow,
                Remarks = reason
            });
        }

        private static int ParseRequiredPin(string? raw, string fieldName)
        {
            var digits = string.IsNullOrWhiteSpace(raw)
                ? string.Empty
                : new string(raw.Where(char.IsDigit).ToArray());
            if (digits.Length != 6 || !int.TryParse(digits, out int pin))
            {
                throw new InvalidOperationException(
                    $"Cannot generate e-Invoice payload: valid 6-digit {fieldName} is required.");
            }
            return pin;
        }

        private static string Base64UrlEncode(byte[] bytes)
        {
            return Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
        }
    }
}
