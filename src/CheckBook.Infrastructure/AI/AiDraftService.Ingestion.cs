using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.AI.DTOs;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.AI;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Taxation;
using Microsoft.EntityFrameworkCore;

namespace CheckBook.Infrastructure.AI
{
    public partial class AiDraftService
    {
        public async Task<AiDraftResponseDto> IngestBankSmsAsync(
            BankSmsIngestDto dto,
            int companyId,
            string username,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(dto.RawText))
                throw new BusinessException("SMS text is required.");

            var normalizedText = BankSmsParser.NormalizeText(dto.RawText);
            var sourceHash = BankSmsParser.ComputeSha256Hex(normalizedText);
            var preview = normalizedText.Length > 500 ? normalizedText[..500] : normalizedText;

            if (await _context.AiDraftSuggestions.AnyAsync(x => x.CompanyId == companyId && x.SourceHash == sourceHash, ct))
            {
                throw new BusinessException("Duplicate SMS: this message has already been ingested for this company.");
            }

            var fallbackDateUtc = dto.ReceivedAt.HasValue
                ? DateTime.SpecifyKind(dto.ReceivedAt.Value.ToUniversalTime(), DateTimeKind.Utc)
                : DateTime.UtcNow;

            var parsed = BankSmsParser.Parse(normalizedText, fallbackDateUtc);

            if (!parsed.IsAmbiguous && (!parsed.Amount.HasValue || !parsed.IsCredit.HasValue))
            {
                parsed = await TryAiFallbackParseAsync(normalizedText, parsed, fallbackDateUtc, ct);
            }

            if (!string.IsNullOrWhiteSpace(parsed.ExternalReference))
            {
                await EnforceExternalReferenceUniquenessAsync(companyId, parsed.ExternalReference, ct);
            }

            if (parsed.IsAmbiguous || !parsed.Amount.HasValue || parsed.Amount.Value <= 0 || !parsed.IsCredit.HasValue)
            {
                var reason = parsed.AmbiguityReason ?? "Unable to reliably determine transaction amount or direction.";
                var ambiguousDraft = new AiDraftSuggestion
                {
                    CompanyId = companyId,
                    SourceType = AiDraftSourceType.BankSms,
                    TargetType = AiDraftTargetType.AmbiguousReview,
                    Status = AiDraftStatus.PendingReview,
                    SourceHash = sourceHash,
                    BankAccountHint = parsed.BankAccountHint,
                    ExternalReference = parsed.ExternalReference,
                    SourcePreview = preview,
                    Summary = $"Ambiguous SMS flagged for manual review ({reason}). Not auto-converted to voucher.",
                    PayloadJson = "{}",
                    ConfidenceScore = 0.0m,
                    MatchedPartyId = null,
                    WasEdited = false,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = username
                };

                _context.AiDraftSuggestions.Add(ambiguousDraft);
                await _context.SaveChangesAsync(ct);
                return MapToDto(ambiguousDraft);
            }

            var isCredit = parsed.IsCredit.Value;
            var amount = decimal.Round(parsed.Amount.Value, 2, MidpointRounding.AwayFromZero);
            var voucherDate = parsed.TransactionDateUtc ?? fallbackDateUtc;
            voucherDate = DateTime.SpecifyKind(voucherDate, DateTimeKind.Utc);

            var bankAccount = await ResolveBankAccountAsync(companyId, ct);
            var (matchedParty, partyAccountId) = await ResolvePartyAndAccountAsync(companyId, parsed.PartyHint, isCredit, ct);
            var financialYear = await ResolveFinancialYearAsync(companyId, voucherDate, ct);

            if (bankAccount == null || !partyAccountId.HasValue || financialYear == null)
            {
                var missingMsg = bankAccount == null ? "Bank account (AST002) not found"
                    : !partyAccountId.HasValue ? "No matching party or control account found"
                    : "No open Financial Year covers the transaction date";

                var fallbackDraft = new AiDraftSuggestion
                {
                    CompanyId = companyId,
                    SourceType = AiDraftSourceType.BankSms,
                    TargetType = AiDraftTargetType.AmbiguousReview,
                    Status = AiDraftStatus.PendingReview,
                    SourceHash = sourceHash,
                    BankAccountHint = parsed.BankAccountHint,
                    ExternalReference = parsed.ExternalReference,
                    SourcePreview = preview,
                    Summary = $"Manual review required: {missingMsg}.",
                    PayloadJson = "{}",
                    ConfidenceScore = parsed.ConfidenceScore,
                    MatchedPartyId = matchedParty?.Id,
                    WasEdited = false,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = username
                };

                _context.AiDraftSuggestions.Add(fallbackDraft);
                await _context.SaveChangesAsync(ct);
                return MapToDto(fallbackDraft);
            }

            if (voucherDate < financialYear.StartDate || voucherDate > financialYear.EndDate)
            {
                voucherDate = DateTime.SpecifyKind(financialYear.StartDate, DateTimeKind.Utc);
            }

            var voucherType = isCredit ? "Receipt" : "Payment";
            var narrationParty = matchedParty?.PartyName ?? parsed.PartyHint ?? "Unmatched Party";
            var narrationRef = string.IsNullOrWhiteSpace(parsed.ExternalReference) ? "" : $" (Ref: {parsed.ExternalReference})";

            var voucherDto = new VoucherCreateUpdateDto
            {
                CompanyId = companyId,
                FinancialYearId = financialYear.Id,
                VoucherDate = voucherDate,
                VoucherType = voucherType,
                Narration = $"AI Draft {voucherType}: {narrationParty}{narrationRef}",
                Status = "Draft",
                InstrumentType = parsed.InstrumentType ?? "UPI",
                InstrumentNo = parsed.ExternalReference,
                InstrumentDate = voucherDate,
                Lines = isCredit
                    ? new List<VoucherLineDto>
                    {
                        new() { AccountId = bankAccount.Id, Debit = amount, Credit = 0, Remarks = "Bank Receipt (AI Draft)" },
                        new() { AccountId = partyAccountId.Value, Debit = 0, Credit = amount, Remarks = $"From {narrationParty}" }
                    }
                    : new List<VoucherLineDto>
                    {
                        new() { AccountId = partyAccountId.Value, Debit = amount, Credit = 0, Remarks = $"To {narrationParty}" },
                        new() { AccountId = bankAccount.Id, Debit = 0, Credit = amount, Remarks = "Bank Payment (AI Draft)" }
                    }
            };

            await ValidateVoucherPayloadAsync(voucherDto, companyId, ct);

            var targetType = isCredit ? AiDraftTargetType.ReceiptVoucher : AiDraftTargetType.PaymentVoucher;
            var payloadJson = JsonSerializer.Serialize(voucherDto);

            var draft = new AiDraftSuggestion
            {
                CompanyId = companyId,
                SourceType = AiDraftSourceType.BankSms,
                TargetType = targetType,
                Status = AiDraftStatus.PendingReview,
                SourceHash = sourceHash,
                BankAccountHint = parsed.BankAccountHint ?? bankAccount.AccountCode,
                ExternalReference = parsed.ExternalReference,
                SourcePreview = preview,
                Summary = $"{voucherType} of {amount:N2} {(isCredit ? "from" : "to")} {narrationParty}{narrationRef}",
                PayloadJson = payloadJson,
                ConfidenceScore = parsed.ConfidenceScore,
                MatchedPartyId = matchedParty?.Id,
                WasEdited = false,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = username
            };

            _context.AiDraftSuggestions.Add(draft);
            await _context.SaveChangesAsync(ct);

            return MapToDto(draft);
        }

        public async Task<AiDraftResponseDto> IngestOrderTextAsync(
            OrderTextIngestDto dto,
            int companyId,
            string username,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(dto.RawText))
                throw new BusinessException("Order text is required.");

            var normalizedText = BankSmsParser.NormalizeText(dto.RawText);
            var normalizedPhone = MultimodalOrderParser.NormalizeLast10Digits(dto.CallerPhone);
            var hashInput = string.IsNullOrEmpty(normalizedPhone) ? normalizedText : $"{normalizedText}|{normalizedPhone}";
            var sourceHash = BankSmsParser.ComputeSha256Hex(hashInput);
            var preview = normalizedText.Length > 500 ? normalizedText[..500] : normalizedText;

            if (await _context.AiDraftSuggestions.AnyAsync(x => x.CompanyId == companyId && x.SourceHash == sourceHash, ct))
            {
                throw new BusinessException("Duplicate order text: this message has already been ingested for this company.");
            }

            const string systemPrompt = """
                Parse this Gujarati, Hinglish, or English WhatsApp sales order into JSON:
                { "isOrder": bool, "partyHint": string|null, "summary": string, "items": [{ "productHint": string, "quantity": number }] }
                If this is not a product order or is unclear, set isOrder=false.
                """;

            var aiJson = await _aiProvider.GenerateJsonAsync(systemPrompt, normalizedText, ct);
            var extracted = MultimodalOrderParser.TryParseAiOrderJson(aiJson)
                ?? MultimodalOrderParser.ParseOrderTextDeterministic(normalizedText);

            var invoiceDateUtc = DateTime.SpecifyKind((dto.ReceivedAt ?? DateTime.UtcNow).ToUniversalTime().Date, DateTimeKind.Utc);
            return await BuildSalesOrderDraftAsync(
                sourceType: AiDraftSourceType.OrderText,
                sourceHash: sourceHash,
                sourcePreview: preview,
                callerPhone: dto.CallerPhone,
                extracted: extracted,
                invoiceDateUtc: invoiceDateUtc,
                companyId: companyId,
                username: username,
                ct: ct);
        }

        public async Task<AiDraftResponseDto> IngestCallAudioAsync(
            CallAudioIngestDto dto,
            int companyId,
            string username,
            CancellationToken ct = default)
        {
            if (dto.AudioBytes == null || dto.AudioBytes.Length == 0)
                throw new BusinessException("Audio file is required.");

            if (dto.AudioBytes.Length > MaxMediaSizeBytes)
                throw new BusinessException("Audio file exceeds the maximum allowed size of 15 MB.");

            var mimeType = MultimodalOrderParser.NormalizeMimeType(dto.MimeType);
            if (!AllowedAudioMimeTypes.Contains(mimeType))
                throw new BusinessException($"Unsupported audio mime type '{dto.MimeType}'.");

            var normalizedPhone = MultimodalOrderParser.NormalizeLast10Digits(dto.CallerPhone);
            var sourceHash = MultimodalOrderParser.ComputeBytesSha256Hex(dto.AudioBytes, normalizedPhone);

            if (await _context.AiDraftSuggestions.AnyAsync(x => x.CompanyId == companyId && x.SourceHash == sourceHash, ct))
            {
                throw new BusinessException("Duplicate call audio: this recording has already been ingested for this company.");
            }

            const string systemPrompt = """
                Listen to this Gujarati, Hindi, or English business phone call recording and extract any sales order into JSON:
                { "isOrder": bool, "partyHint": string|null, "summary": string, "items": [{ "productHint": string, "quantity": number }] }
                If it is a personal call, non-order inquiry, or unclear audio, set isOrder=false and explain in summary.
                """;

            const string userPrompt = "Extract the sales order and provide a concise summary.";

            var aiJson = await _aiProvider.GenerateMultimodalJsonAsync(systemPrompt, userPrompt, dto.AudioBytes, mimeType, ct);
            var extracted = MultimodalOrderParser.TryParseAiOrderJson(aiJson)
                ?? new ExtractedOrderPayload(false, null, null, null, null, "Call audio could not be parsed into a valid order.", new List<ExtractedOrderLine>());

            var phoneLabel = string.IsNullOrWhiteSpace(normalizedPhone) ? "unknown" : normalizedPhone;
            var preview = $"Call Audio ({mimeType}, {dto.AudioBytes.Length} bytes, caller: {phoneLabel})";
            if (preview.Length > 500) preview = preview[..500];

            var invoiceDateUtc = DateTime.SpecifyKind((dto.ReceivedAt ?? DateTime.UtcNow).ToUniversalTime().Date, DateTimeKind.Utc);
            return await BuildSalesOrderDraftAsync(
                sourceType: AiDraftSourceType.CallAudio,
                sourceHash: sourceHash,
                sourcePreview: preview,
                callerPhone: dto.CallerPhone,
                extracted: extracted,
                invoiceDateUtc: invoiceDateUtc,
                companyId: companyId,
                username: username,
                ct: ct);
        }

        public async Task<AiDraftResponseDto> IngestBillImageAsync(
            BillImageIngestDto dto,
            int companyId,
            string username,
            CancellationToken ct = default)
        {
            if (dto.FileBytes == null || dto.FileBytes.Length == 0)
                throw new BusinessException("Bill image or PDF file is required.");

            if (dto.FileBytes.Length > MaxMediaSizeBytes)
                throw new BusinessException("Bill file exceeds the maximum allowed size of 15 MB.");

            var mimeType = MultimodalOrderParser.NormalizeMimeType(dto.MimeType);
            if (!AllowedBillMimeTypes.Contains(mimeType))
                throw new BusinessException($"Unsupported bill mime type '{dto.MimeType}'.");

            var sourceHash = MultimodalOrderParser.ComputeBytesSha256Hex(dto.FileBytes);
            if (await _context.AiDraftSuggestions.AnyAsync(x => x.CompanyId == companyId && x.SourceHash == sourceHash, ct))
            {
                throw new BusinessException("Duplicate bill: this file has already been ingested for this company.");
            }

            const string systemPrompt = """
                Extract supplier purchase bill fields from this image or PDF as JSON:
                { "isOrder": bool, "supplierName": string|null, "supplierGstin": string|null, "billNo": string|null, "billDate": "yyyy-MM-dd"|null, "summary": string, "items": [{ "productName": string, "quantity": number, "rate": number|null, "discount": number|null, "batchNo": string|null, "expiryDate": "yyyy-MM-dd"|null }] }
                If unreadable or not a purchase bill, set isOrder=false.
                """;

            var aiJson = await _aiProvider.GenerateMultimodalJsonAsync(systemPrompt, "Extract purchase bill details.", dto.FileBytes, mimeType, ct);
            var extracted = MultimodalOrderParser.TryParseAiOrderJson(aiJson)
                ?? new ExtractedOrderPayload(false, null, null, null, null, "Bill image/PDF could not be parsed.", new List<ExtractedOrderLine>());

            var normalizedBillNo = BankSmsParser.NormalizeReference(extracted.BillNo);
            if (!string.IsNullOrWhiteSpace(normalizedBillNo))
            {
                if (await _context.AiDraftSuggestions.AnyAsync(x => x.CompanyId == companyId && x.ExternalReference == normalizedBillNo, ct))
                {
                    throw new BusinessException($"Duplicate bill: Bill No '{normalizedBillNo}' already exists in AI Draft Inbox.");
                }
                if (await _context.Invoices.AnyAsync(i => i.CompanyId == companyId && i.InvoiceType == "Purchase" && !i.IsCancelled && i.InvoiceNo == normalizedBillNo, ct))
                {
                    throw new BusinessException($"Duplicate bill: Purchase Invoice '{normalizedBillNo}' already exists.");
                }
            }

            var preview = $"Bill Document ({mimeType}, {dto.FileBytes.Length} bytes{(string.IsNullOrWhiteSpace(dto.FileName) ? "" : $", {dto.FileName}")})";
            if (preview.Length > 500) preview = preview[..500];

            var billDateUtc = extracted.BillDateUtc ?? DateTime.SpecifyKind((dto.ReceivedAt ?? DateTime.UtcNow).ToUniversalTime().Date, DateTimeKind.Utc);
            return await BuildPurchaseBillDraftAsync(
                sourceHash: sourceHash,
                sourcePreview: preview,
                normalizedBillNo: normalizedBillNo,
                extracted: extracted,
                billDateUtc: billDateUtc,
                companyId: companyId,
                username: username,
                ct: ct);
        }

        private async Task<BankSmsParseResult> TryAiFallbackParseAsync(
            string normalizedText,
            BankSmsParseResult deterministic,
            DateTime fallbackDateUtc,
            CancellationToken ct)
        {
            const string systemPrompt = """
                Extract Indian bank/UPI SMS fields as JSON:
                { "isAmbiguous": bool, "ambiguityReason": string|null, "isCredit": bool|null, "amount": number|null, "externalReference": string|null, "bankAccountHint": string|null, "partyHint": string|null, "instrumentType": string|null }
                Mark isAmbiguous=true for reversals, refunds, failed txns, bank charges, interest, or self-transfers.
                """;

            var json = await _aiProvider.GenerateJsonAsync(systemPrompt, normalizedText, ct);
            if (string.IsNullOrWhiteSpace(json))
                return deterministic;

            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                bool isAmbiguous = root.TryGetProperty("isAmbiguous", out var ambProp) && ambProp.ValueKind == JsonValueKind.True;
                string? ambReason = root.TryGetProperty("ambiguityReason", out var rProp) && rProp.ValueKind == JsonValueKind.String ? rProp.GetString() : null;
                bool? isCredit = root.TryGetProperty("isCredit", out var crProp) && (crProp.ValueKind == JsonValueKind.True || crProp.ValueKind == JsonValueKind.False)
                    ? crProp.GetBoolean()
                    : deterministic.IsCredit;

                decimal? amount = deterministic.Amount;
                if (!amount.HasValue && root.TryGetProperty("amount", out var amtProp) && amtProp.TryGetDecimal(out var aiAmt) && aiAmt > 0)
                    amount = aiAmt;

                string? extRef = deterministic.ExternalReference;
                if (string.IsNullOrWhiteSpace(extRef) && root.TryGetProperty("externalReference", out var refProp) && refProp.ValueKind == JsonValueKind.String)
                    extRef = BankSmsParser.NormalizeReference(refProp.GetString());

                string? accHint = deterministic.BankAccountHint;
                if (string.IsNullOrWhiteSpace(accHint) && root.TryGetProperty("bankAccountHint", out var accProp) && accProp.ValueKind == JsonValueKind.String)
                    accHint = accProp.GetString();

                string? partyHint = deterministic.PartyHint;
                if (string.IsNullOrWhiteSpace(partyHint) && root.TryGetProperty("partyHint", out var pProp) && pProp.ValueKind == JsonValueKind.String)
                    partyHint = pProp.GetString();

                string? instType = deterministic.InstrumentType;
                if (string.IsNullOrWhiteSpace(instType) && root.TryGetProperty("instrumentType", out var iProp) && iProp.ValueKind == JsonValueKind.String)
                    instType = iProp.GetString();

                return new BankSmsParseResult(
                    IsAmbiguous: isAmbiguous,
                    AmbiguityReason: ambReason,
                    IsCredit: isCredit,
                    Amount: amount,
                    ExternalReference: extRef,
                    BankAccountHint: accHint,
                    PartyHint: partyHint,
                    InstrumentType: instType,
                    TransactionDateUtc: deterministic.TransactionDateUtc ?? fallbackDateUtc,
                    ConfidenceScore: isAmbiguous ? 0.0m : (amount.HasValue && isCredit.HasValue ? 0.70m : 0.0m));
            }
            catch
            {
                return deterministic;
            }
        }

        private async Task<AiDraftResponseDto> BuildSalesOrderDraftAsync(
            AiDraftSourceType sourceType,
            string sourceHash,
            string sourcePreview,
            string? callerPhone,
            ExtractedOrderPayload extracted,
            DateTime invoiceDateUtc,
            int companyId,
            string username,
            CancellationToken ct)
        {
            if (!extracted.IsOrder || extracted.Items.Count == 0)
            {
                return await SaveAmbiguousDraftAsync(
                    sourceType,
                    sourceHash,
                    null,
                    sourcePreview,
                    extracted.Summary ?? "Non-order or unclear message; flagged for manual review.",
                    null,
                    companyId,
                    username,
                    ct);
            }

            var party = await ResolveOrderPartyAsync(companyId, callerPhone, extracted.PartyHint, ct);
            var matchedItems = await ResolveProductsForLinesAsync(companyId, extracted.Items, ct);

            if (party == null || matchedItems == null)
            {
                var reason = party == null
                    ? "Could not match customer party from phone or text."
                    : "One or more ordered items could not be unambiguously matched to active products.";

                return await SaveAmbiguousDraftAsync(
                    sourceType,
                    sourceHash,
                    null,
                    sourcePreview,
                    $"{reason} {(extracted.Summary ?? string.Empty)}".Trim(),
                    party?.Id,
                    companyId,
                    username,
                    ct);
            }

            var fy = await ResolveFinancialYearAsync(companyId, invoiceDateUtc, ct);
            var company = await _context.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId, ct);
            if (fy == null || company == null)
            {
                return await SaveAmbiguousDraftAsync(
                    sourceType,
                    sourceHash,
                    null,
                    sourcePreview,
                    "No open Financial Year covers the order date.",
                    party.Id,
                    companyId,
                    username,
                    ct);
            }

            var clampedDate = invoiceDateUtc < fy.StartDate || invoiceDateUtc > fy.EndDate
                ? DateTime.SpecifyKind(fy.StartDate, DateTimeKind.Utc)
                : invoiceDateUtc;

            var warehouseId = await ResolveDefaultWarehouseIdAsync(companyId, ct);
            var placeOfSupply = !string.IsNullOrWhiteSpace(party.StateCode) ? party.StateCode : company.StateCode;

            var dto = new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                WarehouseId = warehouseId,
                InvoiceType = "Sales",
                InvoiceDate = clampedDate,
                PlaceOfSupply = placeOfSupply,
                PartyId = party.Id,
                Remarks = string.IsNullOrWhiteSpace(extracted.Summary)
                    ? $"AI Draft Sales Order ({sourceType})"
                    : $"AI Draft ({sourceType}): {extracted.Summary}",
                Items = matchedItems.Select(m =>
                {
                    var taxable = decimal.Round(m.Line.Quantity * m.Product.SalePrice, 2, MidpointRounding.AwayFromZero);
                    var tax = decimal.Round(taxable * m.Product.GSTPercent / 100m, 2, MidpointRounding.AwayFromZero);
                    return new InvoiceItemCreateDto
                    {
                        ProductId = m.Product.Id,
                        Quantity = m.Line.Quantity,
                        Rate = m.Product.SalePrice,
                        Discount = 0,
                        GSTPercent = m.Product.GSTPercent,
                        Amount = taxable + tax,
                        IsPriceOverridden = false
                    };
                }).ToList()
            };

            var draft = new AiDraftSuggestion
            {
                CompanyId = companyId,
                SourceType = sourceType,
                TargetType = AiDraftTargetType.SalesInvoice,
                Status = AiDraftStatus.PendingReview,
                SourceHash = sourceHash,
                SourcePreview = sourcePreview,
                Summary = $"Sales Order for {party.PartyName}: {string.Join(", ", matchedItems.Select(x => $"{x.Line.Quantity} x {x.Product.ProductName}"))}",
                PayloadJson = JsonSerializer.Serialize(dto),
                ConfidenceScore = 0.85m,
                MatchedPartyId = party.Id,
                WasEdited = false,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = username
            };

            _context.AiDraftSuggestions.Add(draft);
            await _context.SaveChangesAsync(ct);
            return MapToDto(draft);
        }

        private async Task<AiDraftResponseDto> BuildPurchaseBillDraftAsync(
            string sourceHash,
            string sourcePreview,
            string? normalizedBillNo,
            ExtractedOrderPayload extracted,
            DateTime billDateUtc,
            int companyId,
            string username,
            CancellationToken ct)
        {
            if (!extracted.IsOrder || extracted.Items.Count == 0)
            {
                return await SaveAmbiguousDraftAsync(
                    AiDraftSourceType.BillImage,
                    sourceHash,
                    normalizedBillNo,
                    sourcePreview,
                    extracted.Summary ?? "Bill document could not be parsed into line items.",
                    null,
                    companyId,
                    username,
                    ct);
            }

            var supplier = await ResolveSupplierAsync(companyId, extracted.PartyGstin, extracted.PartyHint, ct);
            var matchedItems = await ResolveProductsForLinesAsync(companyId, extracted.Items, ct);

            if (supplier == null || matchedItems == null)
            {
                var reason = supplier == null
                    ? "Could not match supplier by GSTIN or name."
                    : "One or more bill items could not be unambiguously matched to active products.";

                return await SaveAmbiguousDraftAsync(
                    AiDraftSourceType.BillImage,
                    sourceHash,
                    normalizedBillNo,
                    sourcePreview,
                    $"{reason} {(extracted.Summary ?? string.Empty)}".Trim(),
                    supplier?.Id,
                    companyId,
                    username,
                    ct);
            }

            var fy = await ResolveFinancialYearAsync(companyId, billDateUtc, ct);
            var company = await _context.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId, ct);
            if (fy == null || company == null)
            {
                return await SaveAmbiguousDraftAsync(
                    AiDraftSourceType.BillImage,
                    sourceHash,
                    normalizedBillNo,
                    sourcePreview,
                    "No open Financial Year covers the bill date.",
                    supplier.Id,
                    companyId,
                    username,
                    ct);
            }

            var clampedDate = billDateUtc < fy.StartDate || billDateUtc > fy.EndDate
                ? DateTime.SpecifyKind(fy.StartDate, DateTimeKind.Utc)
                : billDateUtc;

            var warehouseId = await ResolveDefaultWarehouseIdAsync(companyId, ct);
            var placeOfSupply = !string.IsNullOrWhiteSpace(supplier.StateCode) ? supplier.StateCode : company.StateCode;

            var dto = new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                WarehouseId = warehouseId,
                InvoiceType = "Purchase",
                InvoiceDate = clampedDate,
                PlaceOfSupply = placeOfSupply,
                PartyId = supplier.Id,
                Remarks = $"AI Draft Purchase Bill{(string.IsNullOrWhiteSpace(normalizedBillNo) ? "" : $" #{normalizedBillNo}")}",
                Items = matchedItems.Select(m =>
                {
                    var rate = m.Line.Rate ?? m.Product.PurchasePrice;
                    var discount = m.Line.Discount ?? 0m;
                    var taxable = Math.Max(0, decimal.Round(m.Line.Quantity * rate, 2, MidpointRounding.AwayFromZero) - discount);
                    var tax = decimal.Round(taxable * m.Product.GSTPercent / 100m, 2, MidpointRounding.AwayFromZero);
                    return new InvoiceItemCreateDto
                    {
                        ProductId = m.Product.Id,
                        Quantity = m.Line.Quantity,
                        Rate = rate,
                        Discount = discount,
                        GSTPercent = m.Product.GSTPercent,
                        Amount = taxable + tax,
                        BatchNo = m.Line.BatchNo,
                        ExpiryDate = m.Line.ExpiryDateUtc,
                        ItcEligibility = ItcEligibility.Eligible
                    };
                }).ToList()
            };

            var draft = new AiDraftSuggestion
            {
                CompanyId = companyId,
                SourceType = AiDraftSourceType.BillImage,
                TargetType = AiDraftTargetType.PurchaseInvoice,
                Status = AiDraftStatus.PendingReview,
                SourceHash = sourceHash,
                ExternalReference = normalizedBillNo,
                SourcePreview = sourcePreview,
                Summary = $"Purchase Bill{(string.IsNullOrWhiteSpace(normalizedBillNo) ? "" : $" #{normalizedBillNo}")} from {supplier.PartyName}: {matchedItems.Count} item(s)",
                PayloadJson = JsonSerializer.Serialize(dto),
                ConfidenceScore = 0.85m,
                MatchedPartyId = supplier.Id,
                WasEdited = false,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = username
            };

            _context.AiDraftSuggestions.Add(draft);
            await _context.SaveChangesAsync(ct);
            return MapToDto(draft);
        }

        private async Task<AiDraftResponseDto> SaveAmbiguousDraftAsync(
            AiDraftSourceType sourceType,
            string sourceHash,
            string? externalRef,
            string sourcePreview,
            string summary,
            int? matchedPartyId,
            int companyId,
            string username,
            CancellationToken ct)
        {
            var ambiguous = new AiDraftSuggestion
            {
                CompanyId = companyId,
                SourceType = sourceType,
                TargetType = AiDraftTargetType.AmbiguousReview,
                Status = AiDraftStatus.PendingReview,
                SourceHash = sourceHash,
                ExternalReference = externalRef,
                SourcePreview = sourcePreview,
                Summary = summary.Length > 1000 ? summary[..1000] : summary,
                PayloadJson = "{}",
                ConfidenceScore = 0.0m,
                MatchedPartyId = matchedPartyId,
                WasEdited = false,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = username
            };

            _context.AiDraftSuggestions.Add(ambiguous);
            await _context.SaveChangesAsync(ct);
            return MapToDto(ambiguous);
        }
    }
}
