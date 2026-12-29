using CheckBook.Application.Reports.Taxation.DTOs;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Application.Reports.Taxation.Interfaces
{
    public interface ITdsTcsReportService
    {
        Task<TdsTcsSummaryDto> GetTdsTcsSummaryAsync(int companyId, DateTime? fromDate = null, DateTime? toDate = null, CancellationToken ct = default);
        Task<GstExportFileDto> ExportTdsTcsExcelAsync(int companyId, DateTime? fromDate = null, DateTime? toDate = null, CancellationToken ct = default);
    }
}
