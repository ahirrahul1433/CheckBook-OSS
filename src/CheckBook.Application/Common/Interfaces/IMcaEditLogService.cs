using CheckBook.Application.Masters.DTOs;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.Application.Common.Interfaces
{
    public interface IMcaEditLogService
    {
        Task<List<AuditEditLogDto>> GetEditLogsAsync(
            int companyId,
            string? entityType = null,
            string? username = null,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            int page = 1,
            int pageSize = 50);

        Task<byte[]> ExportEditLogExcelAsync(
            int companyId,
            string? entityType = null,
            string? username = null,
            DateTime? fromDate = null,
            DateTime? toDate = null);
    }
}
