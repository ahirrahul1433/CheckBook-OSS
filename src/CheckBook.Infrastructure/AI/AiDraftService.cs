using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.AI;
using CheckBook.Application.AI.DTOs;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Domain.AI;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CheckBook.Infrastructure.AI
{
    public partial class AiDraftService : IAiDraftService
    {
        public const int MaxMediaSizeBytes = 15 * 1024 * 1024;

        private static readonly HashSet<string> AllowedAudioMimeTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "audio/mp3", "audio/mpeg", "audio/wav", "audio/mp4", "audio/m4a", "audio/ogg", "audio/amr", "audio/webm"
        };

        private static readonly HashSet<string> AllowedBillMimeTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "image/jpeg", "image/png", "image/webp", "application/pdf"
        };

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private readonly ApplicationDbContext _context;
        private readonly IVoucherService _voucherService;
        private readonly IInvoiceService _invoiceService;
        private readonly IAiModelProvider _aiProvider;
        private readonly bool _allowNonRelationalForTests;

        public AiDraftService(
            ApplicationDbContext context,
            IVoucherService voucherService,
            IInvoiceService invoiceService,
            IAiModelProvider aiProvider,
            bool allowNonRelationalForTests = false)
        {
            _context = context;
            _voucherService = voucherService;
            _invoiceService = invoiceService;
            _aiProvider = aiProvider;
            _allowNonRelationalForTests = allowNonRelationalForTests;
        }

        public async Task<IReadOnlyList<AiDraftResponseDto>> GetDraftsAsync(
            int companyId,
            AiDraftStatus? status = null,
            AiDraftSourceType? sourceType = null,
            CancellationToken ct = default)
        {
            var query = _context.AiDraftSuggestions
                .AsNoTracking()
                .Where(x => x.CompanyId == companyId);

            if (status.HasValue)
                query = query.Where(x => x.Status == status.Value);

            if (sourceType.HasValue)
                query = query.Where(x => x.SourceType == sourceType.Value);

            var items = await query
                .OrderByDescending(x => x.CreatedAt)
                .ThenByDescending(x => x.Id)
                .ToListAsync(ct);

            return items.Select(MapToDto).ToList();
        }

        public async Task<AiDraftResponseDto> ApproveDraftAsync(
            int draftId,
            int companyId,
            string username,
            string? editedPayloadJson = null,
            CancellationToken ct = default)
        {
            var isRelational = _context.Database.IsRelational();
            if (!isRelational && !_allowNonRelationalForTests)
            {
                throw new BusinessException("Atomic relational database transaction is required to approve and post AI drafts.");
            }

            await using var transaction = isRelational ? await _context.Database.BeginTransactionAsync(ct) : null;
            try
            {
                var draft = await _context.AiDraftSuggestions
                    .FirstOrDefaultAsync(x => x.Id == draftId && x.CompanyId == companyId, ct);

                if (draft == null)
                    throw new KeyNotFoundException("AI draft suggestion not found.");

                if (draft.Status != AiDraftStatus.PendingReview)
                    throw new BusinessException($"AI draft is already {draft.Status} and cannot be approved.");

                bool wasEdited = !string.IsNullOrWhiteSpace(editedPayloadJson);
                string payloadJson = wasEdited ? editedPayloadJson! : draft.PayloadJson;

                if (draft.TargetType == AiDraftTargetType.AmbiguousReview)
                {
                    if (!wasEdited)
                        throw new BusinessException("Ambiguous AI drafts cannot be auto-posted. Please review manually.");

                    var resolvedTarget = ResolveEditedTargetType(payloadJson);
                    if (resolvedTarget == null)
                        throw new BusinessException("Ambiguous AI drafts cannot be auto-posted. Please specify a valid targetType or complete invoice/voucher payload.");

                    draft.TargetType = resolvedTarget.Value;
                }

                if (draft.TargetType == AiDraftTargetType.SalesInvoice || draft.TargetType == AiDraftTargetType.PurchaseInvoice)
                {
                    await ApproveInvoiceDraftAsync(draft, companyId, username, wasEdited, payloadJson, ct);
                }
                else if (draft.TargetType == AiDraftTargetType.ReceiptVoucher || draft.TargetType == AiDraftTargetType.PaymentVoucher)
                {
                    await ApproveVoucherDraftAsync(draft, companyId, username, wasEdited, payloadJson, ct);
                }
                else
                {
                    throw new BusinessException($"Target type {draft.TargetType} is not supported for approval.");
                }

                await _context.SaveChangesAsync(ct);
                if (transaction != null)
                {
                    await transaction.CommitAsync(ct);
                }

                return MapToDto(draft);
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

        private static AiDraftTargetType? ResolveEditedTargetType(string payloadJson)
        {
            try
            {
                using var doc = JsonDocument.Parse(payloadJson);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return null;

                foreach (var prop in root.EnumerateObject())
                {
                    if (string.Equals(prop.Name, "targetType", StringComparison.OrdinalIgnoreCase))
                    {
                        if (prop.Value.ValueKind == JsonValueKind.String &&
                            Enum.TryParse<AiDraftTargetType>(prop.Value.GetString(), ignoreCase: true, out var parsed) &&
                            parsed != AiDraftTargetType.AmbiguousReview)
                        {
                            return parsed;
                        }
                        if (prop.Value.ValueKind == JsonValueKind.Number &&
                            prop.Value.TryGetInt32(out var numVal) &&
                            Enum.IsDefined(typeof(AiDraftTargetType), numVal))
                        {
                            var cast = (AiDraftTargetType)numVal;
                            if (cast != AiDraftTargetType.AmbiguousReview)
                                return cast;
                        }
                    }
                }

                bool hasItems = root.TryGetProperty("items", out var itemsProp) && itemsProp.ValueKind == JsonValueKind.Array && itemsProp.GetArrayLength() > 0;
                if (!hasItems)
                    hasItems = root.TryGetProperty("Items", out var itemsPascal) && itemsPascal.ValueKind == JsonValueKind.Array && itemsPascal.GetArrayLength() > 0;

                if (hasItems)
                {
                    string? invType = null;
                    if (root.TryGetProperty("invoiceType", out var itProp) && itProp.ValueKind == JsonValueKind.String)
                        invType = itProp.GetString();
                    else if (root.TryGetProperty("InvoiceType", out var itPascal) && itPascal.ValueKind == JsonValueKind.String)
                        invType = itPascal.GetString();

                    if (string.Equals(invType, "Purchase", StringComparison.OrdinalIgnoreCase))
                        return AiDraftTargetType.PurchaseInvoice;
                    if (string.Equals(invType, "Sales", StringComparison.OrdinalIgnoreCase))
                        return AiDraftTargetType.SalesInvoice;
                }

                bool hasLines = root.TryGetProperty("lines", out var linesProp) && linesProp.ValueKind == JsonValueKind.Array && linesProp.GetArrayLength() > 0;
                if (!hasLines)
                    hasLines = root.TryGetProperty("Lines", out var linesPascal) && linesPascal.ValueKind == JsonValueKind.Array && linesPascal.GetArrayLength() > 0;

                if (hasLines)
                {
                    string? vType = null;
                    if (root.TryGetProperty("voucherType", out var vtProp) && vtProp.ValueKind == JsonValueKind.String)
                        vType = vtProp.GetString();
                    else if (root.TryGetProperty("VoucherType", out var vtPascal) && vtPascal.ValueKind == JsonValueKind.String)
                        vType = vtPascal.GetString();

                    if (string.Equals(vType, "Receipt", StringComparison.OrdinalIgnoreCase))
                        return AiDraftTargetType.ReceiptVoucher;
                    if (string.Equals(vType, "Payment", StringComparison.OrdinalIgnoreCase))
                        return AiDraftTargetType.PaymentVoucher;
                }
            }
            catch (JsonException)
            {
                return null;
            }

            return null;
        }

        public async Task<AiDraftResponseDto> RejectDraftAsync(
            int draftId,
            int companyId,
            string username,
            string? reason = null,
            CancellationToken ct = default)
        {
            var draft = await _context.AiDraftSuggestions
                .FirstOrDefaultAsync(x => x.Id == draftId && x.CompanyId == companyId, ct);

            if (draft == null)
                throw new KeyNotFoundException("AI draft suggestion not found.");

            if (draft.Status != AiDraftStatus.PendingReview)
                throw new BusinessException($"AI draft is already {draft.Status} and cannot be rejected.");

            draft.Status = AiDraftStatus.Rejected;
            draft.RejectionReason = string.IsNullOrWhiteSpace(reason) ? "Rejected by reviewer." : reason.Trim();
            draft.ReviewedAt = DateTime.UtcNow;
            draft.ReviewedBy = username;

            await _context.SaveChangesAsync(ct);
            return MapToDto(draft);
        }

        private async Task ApproveVoucherDraftAsync(
            AiDraftSuggestion draft,
            int companyId,
            string username,
            bool wasEdited,
            string payloadJson,
            CancellationToken ct)
        {
            VoucherCreateUpdateDto? voucherDto;
            try
            {
                voucherDto = JsonSerializer.Deserialize<VoucherCreateUpdateDto>(payloadJson, JsonOptions);
            }
            catch (JsonException)
            {
                throw new BusinessException("Invalid voucher payload JSON.");
            }

            if (voucherDto == null)
                throw new BusinessException("Invalid voucher payload JSON.");

            voucherDto.CompanyId = companyId;
            voucherDto.VoucherDate = DateTime.SpecifyKind(voucherDto.VoucherDate, DateTimeKind.Utc);
            if (voucherDto.InstrumentDate.HasValue)
                voucherDto.InstrumentDate = DateTime.SpecifyKind(voucherDto.InstrumentDate.Value, DateTimeKind.Utc);

            await ValidateVoucherPayloadAsync(voucherDto, companyId, ct);

            if (!string.IsNullOrWhiteSpace(voucherDto.InstrumentNo))
            {
                var normalizedRef = BankSmsParser.NormalizeReference(voucherDto.InstrumentNo);
                voucherDto.InstrumentNo = normalizedRef;
                var dupJournal = await _context.Journals.AnyAsync(
                    j => j.CompanyId == companyId &&
                         j.InstrumentNo == normalizedRef &&
                         j.Status != JournalStatus.Reversed,
                    ct);
                if (dupJournal)
                {
                    throw new BusinessException($"Duplicate instrument/UTR reference '{normalizedRef}' already exists in ledger.");
                }
            }

            var created = await _voucherService.CreateVoucherAsync(voucherDto, username);
            var posted = await _voucherService.PostVoucherAsync(created.Id, companyId, username);

            draft.Status = AiDraftStatus.Approved;
            draft.WasEdited = wasEdited;
            if (wasEdited)
                draft.PayloadJson = JsonSerializer.Serialize(voucherDto);
            draft.CreatedEntityType = "Journal";
            draft.CreatedEntityId = posted.Id;
            draft.ReviewedAt = DateTime.UtcNow;
            draft.ReviewedBy = username;
        }

        private async Task ApproveInvoiceDraftAsync(
            AiDraftSuggestion draft,
            int companyId,
            string username,
            bool wasEdited,
            string payloadJson,
            CancellationToken ct)
        {
            InvoiceCreateDto? invoiceDto;
            try
            {
                invoiceDto = JsonSerializer.Deserialize<InvoiceCreateDto>(payloadJson, JsonOptions);
            }
            catch (JsonException)
            {
                throw new BusinessException("Invalid invoice payload JSON.");
            }

            if (invoiceDto == null || invoiceDto.Items == null || invoiceDto.Items.Count == 0)
                throw new BusinessException("Invoice draft must contain at least one item.");

            if (invoiceDto.Items.Any(i => i.Quantity <= 0))
                throw new BusinessException("All invoice item quantities must be positive.");

            invoiceDto.CompanyId = companyId;
            invoiceDto.InvoiceType = draft.TargetType == AiDraftTargetType.SalesInvoice ? "Sales" : "Purchase";
            invoiceDto.InvoiceDate = DateTime.SpecifyKind(
                invoiceDto.InvoiceDate == default ? DateTime.UtcNow : invoiceDto.InvoiceDate,
                DateTimeKind.Utc);

            if (invoiceDto.DueDate.HasValue)
                invoiceDto.DueDate = DateTime.SpecifyKind(invoiceDto.DueDate.Value, DateTimeKind.Utc);

            foreach (var item in invoiceDto.Items)
            {
                if (item.MfgDate.HasValue)
                    item.MfgDate = DateTime.SpecifyKind(item.MfgDate.Value, DateTimeKind.Utc);
                if (item.ExpiryDate.HasValue)
                    item.ExpiryDate = DateTime.SpecifyKind(item.ExpiryDate.Value, DateTimeKind.Utc);
            }

            var partyExists = await _context.Parties
                .AnyAsync(p => p.Id == invoiceDto.PartyId && p.CompanyId == companyId && p.IsActive, ct);
            if (!partyExists)
                throw new BusinessException("Party does not exist or does not belong to this company.");

            if (invoiceDto.WarehouseId.HasValue)
            {
                var whExists = await _context.Warehouses
                    .AnyAsync(w => w.Id == invoiceDto.WarehouseId.Value && w.CompanyId == companyId && w.IsActive, ct);
                if (!whExists)
                    throw new BusinessException("Warehouse does not exist or does not belong to this company.");
            }

            var productIds = invoiceDto.Items.Select(i => i.ProductId).Distinct().ToList();
            var validProductCount = await _context.Products
                .CountAsync(p => p.CompanyId == companyId && p.IsActive && productIds.Contains(p.Id), ct);
            if (validProductCount != productIds.Count)
                throw new BusinessException("One or more products do not exist or do not belong to this company.");

            var invoiceId = await _invoiceService.CreateInvoiceAsync(invoiceDto, companyId, username, canOverridePrice: false);

            draft.Status = AiDraftStatus.Approved;
            draft.WasEdited = wasEdited;
            if (wasEdited)
                draft.PayloadJson = JsonSerializer.Serialize(invoiceDto);
            draft.CreatedEntityType = "Invoice";
            draft.CreatedEntityId = invoiceId;
            draft.ReviewedAt = DateTime.UtcNow;
            draft.ReviewedBy = username;
        }
    }
}
