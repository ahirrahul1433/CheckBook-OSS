using CheckBook.Application.Reports.Taxation.DTOs;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.Application.Reports.Taxation.Interfaces
{
    public interface IGstReportService
    {
        Task<Gstr1SummaryDto> GetGstr1SummaryAsync(int companyId, int year, int month);
        Task<Gstr3bSummaryDto> GetGstr3bSummaryAsync(int companyId, int year, int month);
        Task<IEnumerable<CdnrReportDto>> GetCdnrReportAsync(int companyId, int year, int month);
        Task<GstExportFileDto> ExportGstr1JsonAsync(int companyId, int year, int month);
        Task<GstExportFileDto> ExportGstExcelAsync(int companyId, int year, int month);
        Task<Gstr2bReconciliationDto> ReconcileGstr2bAsync(int companyId, int year, int month, string gstr2bJson);
        Task<GstExportFileDto> ExportGstr2bReconciliationExcelAsync(int companyId, int year, int month, string gstr2bJson);
        Task<GstExportFileDto> ExportEWayBillJsonAsync(int companyId, int invoiceId);
        Task<Gstr9SummaryDto> GetGstr9SummaryAsync(int companyId, DateTime? fromDate = null, DateTime? toDate = null);
        Task<GstExportFileDto> ExportGstr9ExcelAsync(int companyId, DateTime? fromDate = null, DateTime? toDate = null);
    }
}
