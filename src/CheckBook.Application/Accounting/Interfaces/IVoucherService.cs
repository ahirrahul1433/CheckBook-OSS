using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Common.DTOs;
using CheckBook.Domain.Accounting;
using System;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace CheckBook.Application.Accounting.Interfaces
{
    public interface IVoucherService
    {
        Task<IEnumerable<VoucherResponseDto>> GetVouchersAsync(
            int companyId,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            string? voucherType = null,
            JournalStatus? status = null,
            bool summaryOnly = false,
            bool excludeInvoiceJournals = false);
        Task<VoucherResponseDto> GetVoucherAsync(int id, int companyId);
        Task<VoucherResponseDto> CreateVoucherAsync(VoucherCreateUpdateDto dto, string username);
        Task<VoucherResponseDto> UpdateVoucherAsync(int id, VoucherCreateUpdateDto dto, string username);
        Task<VoucherResponseDto> PostVoucherAsync(int id, int? companyId, string username);
        Task<VoucherResponseDto> ReverseVoucherAsync(int id, string reason, DateTime? reversalDate, int companyId, string username);
        Task<VoucherResponseDto> AmendVoucherAsync(int id, VoucherCreateUpdateDto dto, int companyId, string username);
        Task DeleteVoucherAsync(int id, int? companyId);
        Task<AuditActionResultDto> AuditVoucherAsync(int id, int companyId, string username, string role);
        Task<AuditActionResultDto> UnlockVoucherAuditAsync(int id, int companyId, string reason, string username);
        Task<string> RenumberVoucherAsync(int id, int companyId, string newNumber, string? reason, string username);
    }
}

