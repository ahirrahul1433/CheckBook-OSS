using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.Accounting.DTOs;

namespace CheckBook.Application.Accounting.Interfaces
{
    public interface IZeroCaComplianceService
    {
        Task<List<FixedAssetDto>> GetFixedAssetsAsync(int companyId, CancellationToken ct = default);

        Task<FixedAssetDto> CreateFixedAssetAsync(
            int companyId,
            FixedAssetCreateDto dto,
            string username,
            CancellationToken ct = default);

        Task<bool> DeleteFixedAssetAsync(int companyId, int id, CancellationToken ct = default);

        Task<DepreciationPostingResultDto> PostDepreciationAsync(
            int companyId,
            int? financialYearId,
            string username,
            CancellationToken ct = default);

        Task<TaxCalendarResponseDto> GetTaxCalendarAsync(
            int companyId,
            DateTime? asOfDate = null,
            CancellationToken ct = default);

        Task<GstWizardResponseDto> GetGstWizardAsync(
            int companyId,
            int year,
            int month,
            CancellationToken ct = default);

        Task<NoticeShieldResponseDto> GetNoticeShieldAsync(
            int companyId,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            CancellationToken ct = default);

        Task<IncomeTaxOptimizerResponseDto> GetIncomeTaxOptimizerAsync(
            int companyId,
            int? financialYearId = null,
            decimal deductions80C = 0m,
            decimal deductions80D = 0m,
            CancellationToken ct = default);
    }
}
