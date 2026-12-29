using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CheckBook.Application.Accounting.DTOs;

namespace CheckBook.Application.Accounting.Interfaces
{
    public interface IOutstandingService
    {
        Task<List<OutstandingDto>> GetCustomerOutstandingAsync(int companyId, int? partyId = null, DateTime? asOfDate = null, int? invoiceId = null, bool outstandingOnly = true);
        Task<List<OutstandingDto>> GetSupplierOutstandingAsync(int companyId, int? partyId = null, DateTime? asOfDate = null, int? invoiceId = null, bool outstandingOnly = true);
        Task<OutstandingAgeingReportDto> GetOutstandingAgeingAsync(int companyId, string type = "Customer", DateTime? asOfDate = null, string? area = null);
    }
}
