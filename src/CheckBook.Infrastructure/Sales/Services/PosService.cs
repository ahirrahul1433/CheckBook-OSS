using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.GST.Constants;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Common.Helpers;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Sales.Services
{
    public class PosService(
        ApplicationDbContext context,
        IInvoiceService invoiceService,
        IVoucherService voucherService) : IPosService
    {
        private readonly ApplicationDbContext _context = context;
        private readonly IInvoiceService _invoiceService = invoiceService;
        private readonly IVoucherService _voucherService = voucherService;

        public async Task<PosShiftDto?> GetActiveShiftAsync(int companyId)
        {
            var shift = await _context.PosShifts
                .AsNoTracking()
                .Where(s => s.CompanyId == companyId && s.Status == "Open")
                .OrderByDescending(s => s.OpenedAtUtc)
                .FirstOrDefaultAsync();

            return shift == null ? null : MapShift(shift);
        }

        public async Task<PosShiftDto> OpenShiftAsync(int companyId, string username, OpenShiftRequestDto dto)
        {
            if (dto.OpeningCash < 0)
                throw new ArgumentException("Opening cash cannot be negative.");

            bool hasOpen = await _context.PosShifts
                .AnyAsync(s => s.CompanyId == companyId && s.Status == "Open");
            if (hasOpen)
                throw new BusinessException(
                    "A POS shift is already open for this company. Please close it before opening a new one.",
                    "POS_SHIFT_ALREADY_OPEN",
                    409);

            var shift = new PosShift
            {
                CompanyId = companyId,
                CashierUserName = string.IsNullOrWhiteSpace(username) ? "Cashier" : username.Trim(),
                OpenedAtUtc = DateTime.UtcNow,
                OpeningCash = Math.Round(dto.OpeningCash, 2, MidpointRounding.AwayFromZero),
                ExpectedCash = Math.Round(dto.OpeningCash, 2, MidpointRounding.AwayFromZero),
                TotalSalesCount = 0,
                CashSalesTotal = 0m,
                UpiSalesTotal = 0m,
                CardSalesTotal = 0m,
                Status = "Open",
                Notes = dto.Notes?.Trim() ?? string.Empty
            };

            _context.PosShifts.Add(shift);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                throw new BusinessException(
                    "A POS shift is already open for this company. Please close it before opening a new one.",
                    "POS_SHIFT_ALREADY_OPEN",
                    409);
            }

            return MapShift(shift);
        }

        public async Task<PosCheckoutResponseDto> CheckoutAsync(int companyId, string username, PosCheckoutRequestDto dto)
        {
            if (dto.Items == null || dto.Items.Count == 0)
                throw new ArgumentException("At least one item is required for POS checkout.");
            if (dto.CashAmount < 0 || dto.UpiAmount < 0 || dto.CardAmount < 0)
                throw new ArgumentException("Payment amounts cannot be negative.");

            var ownsTransaction = _context.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _context.Database.BeginTransactionAsync() : null;

            try
            {
                if (_context.Database.IsRelational())
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync($@"
                        SELECT ""Id"" FROM ""PosShifts""
                        WHERE ""CompanyId"" = {companyId} AND ""Status"" = 'Open'
                        ORDER BY ""OpenedAtUtc"" DESC
                        LIMIT 1
                        FOR UPDATE");
                }

                var shift = await _context.PosShifts
                    .Where(s => s.CompanyId == companyId && s.Status == "Open")
                    .OrderByDescending(s => s.OpenedAtUtc)
                    .FirstOrDefaultAsync();

                if (shift == null)
                    throw new InvalidOperationException("No open POS shift found. Please open a shift before checkout.");

                var company = await _context.Companies.FirstOrDefaultAsync(c => c.Id == companyId);
                if (company == null)
                    throw new InvalidOperationException("Company not found.");

                var fy = await _context.FinancialYears
                    .Where(f => f.CompanyId == companyId && !f.IsClosed)
                    .OrderByDescending(f => f.IsCurrent)
                    .ThenByDescending(f => f.StartDate)
                    .FirstOrDefaultAsync();

                if (fy == null)
                    throw new InvalidOperationException("No active Financial Year found for this company.");

                DateValidationHelper.ValidateOptionalDate(dto.InvoiceDate, "InvoiceDate");
                var invoiceDate = dto.InvoiceDate.HasValue
                    ? DateTime.SpecifyKind(dto.InvoiceDate.Value, DateTimeKind.Utc)
                    : ClampToFinancialYear(DateTime.UtcNow, fy);

                int resolvedWarehouseId = await WarehouseResolutionHelper.ResolveWarehouseIdAsync(_context, companyId, dto.WarehouseId);
                var party = await ResolveOrCreateWalkInPartyAsync(companyId, company, dto.PartyId, username);

                var invoiceCreateDto = new InvoiceCreateDto
                {
                    CompanyId = companyId,
                    FinancialYearId = fy.Id,
                    WarehouseId = resolvedWarehouseId,
                    PartyId = party.Id,
                    InvoiceType = "Sales",
                    InvoiceDate = invoiceDate,
                    IsTaxInclusive = dto.IsTaxInclusive,
                    AllowNegativeStock = dto.AllowNegativeStock,
                    Remarks = string.IsNullOrWhiteSpace(dto.Remarks) ? "POS Counter Sale" : dto.Remarks.Trim(),
                    Items = dto.Items
                };

                int invoiceId = await _invoiceService.CreateInvoiceAsync(invoiceCreateDto, companyId, username, canOverridePrice: false);

                var invoice = await _context.Invoices
                    .Include(i => i.Party)
                    .Include(i => i.Items!).ThenInclude(it => it.Product)
                    .Include(i => i.AdditionalCharges)
                    .FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == companyId);

                if (invoice == null)
                    throw new InvalidOperationException("Created POS invoice could not be retrieved.");

                decimal cashAmt = Math.Round(dto.CashAmount, 2, MidpointRounding.AwayFromZero);
                decimal upiAmt = Math.Round(dto.UpiAmount, 2, MidpointRounding.AwayFromZero);
                decimal cardAmt = Math.Round(dto.CardAmount, 2, MidpointRounding.AwayFromZero);
                decimal totalPaid = cashAmt + upiAmt + cardAmt;

                if (Math.Abs(totalPaid - invoice.NetAmount) > 1.00m)
                {
                    throw new InvalidOperationException(
                        $"Split payment total ({totalPaid:0.00}) must match invoice net amount ({invoice.NetAmount:0.00}) within ₹1.00.");
                }

                decimal remainingOutstanding = invoice.NetAmount;

                if (cashAmt > 0)
                {
                    var cashAccount = await ResolveOrCreateSettlementAccountAsync(
                        companyId,
                        isBank: false);

                    remainingOutstanding = await PostSettlementReceiptAsync(
                        companyId,
                        fy.Id,
                        invoiceDate,
                        username,
                        cashAccount.Id,
                        party.AccountId,
                        invoice.Id,
                        invoice.InvoiceNo,
                        cashAmt,
                        remainingOutstanding,
                        instrumentType: "Cash",
                        narration: $"POS Cash Receipt for {invoice.InvoiceNo}");
                }

                decimal bankAmt = upiAmt + cardAmt;
                if (bankAmt > 0)
                {
                    var bankAccount = await ResolveOrCreateSettlementAccountAsync(
                        companyId,
                        isBank: true);

                    string instrumentType = upiAmt > 0 && cardAmt > 0
                        ? "UPI/Card"
                        : (upiAmt > 0 ? "UPI" : "Card");

                    await PostSettlementReceiptAsync(
                        companyId,
                        fy.Id,
                        invoiceDate,
                        username,
                        bankAccount.Id,
                        party.AccountId,
                        invoice.Id,
                        invoice.InvoiceNo,
                        bankAmt,
                        remainingOutstanding,
                        instrumentType: instrumentType,
                        narration: $"POS {instrumentType} Receipt for {invoice.InvoiceNo}");
                }

                shift.TotalSalesCount += 1;
                shift.CashSalesTotal = Math.Round(shift.CashSalesTotal + cashAmt, 2, MidpointRounding.AwayFromZero);
                shift.UpiSalesTotal = Math.Round(shift.UpiSalesTotal + upiAmt, 2, MidpointRounding.AwayFromZero);
                shift.CardSalesTotal = Math.Round(shift.CardSalesTotal + cardAmt, 2, MidpointRounding.AwayFromZero);
                shift.ExpectedCash = Math.Round(shift.ExpectedCash + cashAmt, 2, MidpointRounding.AwayFromZero);

                await _context.SaveChangesAsync();

                if (transaction != null)
                    await transaction.CommitAsync();

                return new PosCheckoutResponseDto
                {
                    Invoice = MapInvoiceDto(invoice),
                    Shift = MapShift(shift)
                };
            }
            catch
            {
                if (transaction != null)
                    await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<PosShiftDto> CloseShiftAsync(int companyId, string username, CloseShiftRequestDto dto)
        {
            if (dto.ActualCash < 0)
                throw new ArgumentException("Actual cash cannot be negative.");

            var ownsTransaction = _context.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _context.Database.BeginTransactionAsync() : null;
            try
            {
                if (_context.Database.IsRelational())
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync($@"
                        SELECT ""Id"" FROM ""PosShifts""
                        WHERE ""CompanyId"" = {companyId} AND ""Status"" = 'Open'
                        ORDER BY ""OpenedAtUtc"" DESC
                        LIMIT 1
                        FOR UPDATE");
                }

                var shift = await _context.PosShifts
                    .Where(s => s.CompanyId == companyId && s.Status == "Open")
                    .OrderByDescending(s => s.OpenedAtUtc)
                    .FirstOrDefaultAsync();

                if (shift == null)
                    throw new InvalidOperationException("No open POS shift found to close.");

                decimal actualCash = Math.Round(dto.ActualCash, 2, MidpointRounding.AwayFromZero);
                shift.ActualCash = actualCash;
                shift.Variance = Math.Round(actualCash - shift.ExpectedCash, 2, MidpointRounding.AwayFromZero);
                shift.Status = "Closed";
                shift.ClosedAtUtc = DateTime.UtcNow;
                if (!string.IsNullOrWhiteSpace(dto.Notes))
                {
                    shift.Notes = string.IsNullOrWhiteSpace(shift.Notes)
                        ? dto.Notes.Trim()
                        : $"{shift.Notes} | Close: {dto.Notes.Trim()}";
                }

                await _context.SaveChangesAsync();
                if (transaction != null)
                    await transaction.CommitAsync();

                return MapShift(shift);
            }
            catch
            {
                if (transaction != null)
                    await transaction.RollbackAsync();
                throw;
            }
        }

        private async Task<decimal> PostSettlementReceiptAsync(
            int companyId,
            int financialYearId,
            DateTime voucherDate,
            string username,
            int debitAccountId,
            int partyAccountId,
            int invoiceId,
            string invoiceNo,
            decimal amount,
            decimal remainingOutstanding,
            string instrumentType,
            string narration)
        {
            decimal alloc = Math.Min(amount, Math.Max(0m, remainingOutstanding));
            var lines = new List<VoucherLineDto>
            {
                new()
                {
                    AccountId = debitAccountId,
                    Debit = amount,
                    Credit = 0m,
                    Remarks = $"{instrumentType} received against {invoiceNo}"
                }
            };

            if (alloc > 0)
            {
                lines.Add(new VoucherLineDto
                {
                    AccountId = partyAccountId,
                    InvoiceId = invoiceId,
                    Debit = 0m,
                    Credit = alloc,
                    Remarks = $"Settlement for {invoiceNo}"
                });
            }

            decimal unallocated = Math.Round(amount - alloc, 2, MidpointRounding.AwayFromZero);
            if (unallocated > 0)
            {
                lines.Add(new VoucherLineDto
                {
                    AccountId = partyAccountId,
                    InvoiceId = null,
                    Debit = 0m,
                    Credit = unallocated,
                    Remarks = $"POS rounding settlement for {invoiceNo}"
                });
            }

            var voucher = await _voucherService.CreateVoucherAsync(new VoucherCreateUpdateDto
            {
                CompanyId = companyId,
                FinancialYearId = financialYearId,
                VoucherDate = voucherDate,
                VoucherType = "Receipt",
                Narration = narration,
                InstrumentType = instrumentType,
                Lines = lines
            }, username);

            await _voucherService.PostVoucherAsync(voucher.Id, companyId, username);
            return Math.Max(0m, remainingOutstanding - alloc);
        }

        private async Task<Party> ResolveOrCreateWalkInPartyAsync(int companyId, Company company, int? partyId, string username)
        {
            if (partyId.HasValue && partyId.Value > 0)
            {
                var selected = await _context.Parties
                    .FirstOrDefaultAsync(p => p.Id == partyId.Value && p.CompanyId == companyId && p.IsActive);
                if (selected == null)
                    throw new KeyNotFoundException("Selected customer party not found.");
                return selected;
            }

            const string walkInName = "Walk-in Cash Customer";
            var existing = await _context.Parties
                .FirstOrDefaultAsync(p => p.CompanyId == companyId && p.IsActive && p.PartyName == walkInName);
            if (existing != null)
                return existing;

            var account = new Account
            {
                CompanyId = companyId,
                AccountName = walkInName,
                AccountGroup = "Sundry Debtors",
                Nature = AccountNature.Debit,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = username
            };
            _context.Accounts.Add(account);
            await _context.SaveChangesAsync();

            var stateCode = GSTConstants.IsValidStateCode(company.StateCode) ? company.StateCode : "24";
            var walkInParty = new Party
            {
                CompanyId = companyId,
                AccountId = account.Id,
                PartyName = walkInName,
                PartyType = "Customer",
                RegistrationType = RegistrationType.Unregistered,
                State = string.Empty,
                StateCode = stateCode,
                AccountGroup = "Sundry Debtors",
                OpeningBalanceType = "Dr",
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = username
            };
            _context.Parties.Add(walkInParty);
            await _context.SaveChangesAsync();

            return walkInParty;
        }

        private async Task<Account> ResolveOrCreateSettlementAccountAsync(int companyId, bool isBank)
        {
            Account? account;
            if (!isBank)
            {
                account = await _context.Accounts.FirstOrDefaultAsync(a =>
                    a.CompanyId == companyId && a.IsActive &&
                    (a.AccountGroup == "Cash-in-hand" || a.AccountCode == "AST001" || a.AccountName == "Cash"));

                if (account == null)
                {
                    account = new Account
                    {
                        CompanyId = companyId,
                        AccountCode = "AST001",
                        AccountName = "Cash",
                        AccountGroup = "Cash-in-hand",
                        Nature = AccountNature.Debit,
                        IsSystem = true,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    };
                    _context.Accounts.Add(account);
                    await _context.SaveChangesAsync();
                }
                return account;
            }

            account = await _context.Accounts.FirstOrDefaultAsync(a =>
                a.CompanyId == companyId && a.IsActive &&
                (a.AccountGroup == "Bank Accounts" || a.AccountCode == "AST002" || a.AccountName == "Bank Account" || a.AccountGroup.Contains("Bank")));

            if (account == null)
            {
                account = new Account
                {
                    CompanyId = companyId,
                    AccountCode = "AST002",
                    AccountName = "Bank Account",
                    AccountGroup = "Bank Accounts",
                    Nature = AccountNature.Debit,
                    IsSystem = true,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };
                _context.Accounts.Add(account);
                await _context.SaveChangesAsync();
            }
            return account;
        }

        private static DateTime ClampToFinancialYear(DateTime utcNow, FinancialYear fy)
        {
            if (utcNow < fy.StartDate) return fy.StartDate;
            if (utcNow > fy.EndDate) return fy.EndDate;
            return utcNow;
        }

        private static PosShiftDto MapShift(PosShift s) => new()
        {
            Id = s.Id,
            CompanyId = s.CompanyId,
            CashierUserName = s.CashierUserName,
            OpenedAtUtc = s.OpenedAtUtc,
            ClosedAtUtc = s.ClosedAtUtc,
            OpeningCash = s.OpeningCash,
            ExpectedCash = s.ExpectedCash,
            ActualCash = s.ActualCash,
            Variance = s.Variance,
            TotalSalesCount = s.TotalSalesCount,
            CashSalesTotal = s.CashSalesTotal,
            UpiSalesTotal = s.UpiSalesTotal,
            CardSalesTotal = s.CardSalesTotal,
            Status = s.Status,
            Notes = s.Notes
        };

        private static InvoiceDto MapInvoiceDto(Invoice invoice) => new()
        {
            Id = invoice.Id,
            CompanyId = invoice.CompanyId,
            FinancialYearId = invoice.FinancialYearId,
            WarehouseId = invoice.WarehouseId,
            PartyId = invoice.PartyId,
            PartyName = invoice.Party?.PartyName ?? string.Empty,
            InvoiceType = invoice.InvoiceType,
            InvoiceNo = invoice.InvoiceNo,
            InvoiceDate = invoice.InvoiceDate,
            DueDate = invoice.DueDate,
            PlaceOfSupply = invoice.PlaceOfSupply,
            NoteReason = invoice.NoteReason,
            GstReconciliationStatus = invoice.GstReconciliationStatus,
            JournalId = invoice.JournalId,
            GrossAmount = invoice.GrossAmount,
            DiscountAmount = invoice.DiscountAmount,
            TaxAmount = invoice.TaxAmount,
            CGSTAmount = invoice.CGSTAmount,
            SGSTAmount = invoice.SGSTAmount,
            IGSTAmount = invoice.IGSTAmount,
            CessAmount = invoice.CessAmount,
            NetAmount = invoice.NetAmount,
            IsTaxInclusive = invoice.IsTaxInclusive,
            IsReverseCharge = invoice.IsReverseCharge,
            IsExportLut = invoice.IsExportLut,
            LutNumber = invoice.LutNumber,
            AdditionalChargesTotal = invoice.AdditionalChargesTotal,
            Irn = invoice.Irn,
            AckNo = invoice.AckNo,
            AckDate = invoice.AckDate,
            SignedQrCode = invoice.SignedQrCode,
            EInvoiceStatus = invoice.EInvoiceStatus,
            ImsAction = invoice.ImsAction,
            Remarks = invoice.Remarks,
            IsCancelled = invoice.IsCancelled,
            Items = invoice.Items?.Select(it => new InvoiceItemDto
            {
                Id = it.Id,
                ProductId = it.ProductId,
                ProductName = it.Product?.ProductName ?? string.Empty,
                Quantity = it.Quantity,
                FreeQuantity = it.FreeQuantity,
                Rate = it.Rate,
                Discount = it.Discount,
                GSTPercent = it.GSTPercent,
                TaxableAmount = it.TaxableAmount,
                CGSTAmount = it.CGSTAmount,
                SGSTAmount = it.SGSTAmount,
                IGSTAmount = it.IGSTAmount,
                CessPercent = it.CessPercent,
                CessAmount = it.CessAmount,
                Amount = it.Amount,
                IsPriceOverridden = it.IsPriceOverridden,
                OverrideReason = it.OverrideReason ?? string.Empty,
                OriginalInvoiceItemId = it.OriginalInvoiceItemId,
                BatchNo = it.BatchNo,
                MfgDate = it.MfgDate,
                ExpiryDate = it.ExpiryDate,
                ItcEligibility = it.ItcEligibility
            }).ToList() ?? new List<InvoiceItemDto>(),
            AdditionalCharges = invoice.AdditionalCharges?.Select(c => new InvoiceChargeDto
            {
                Id = c.Id,
                ChargeName = c.ChargeName,
                ChargeType = c.ChargeType,
                Amount = c.Amount,
                GSTPercent = c.GSTPercent,
                TaxAmount = c.TaxAmount
            }).ToList() ?? new List<InvoiceChargeDto>()
        };
    }
}
