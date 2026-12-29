using CheckBook.Application.Reports.Inventory.DTOs;

namespace CheckBook.Application.Reports.Inventory.Interfaces
{
    /// <summary>
    /// Product ledger report: per-product inward/outward movement over a date range.
    /// </summary>
    public interface IProductLedgerService
    {
        Task<ProductLedgerDto> GetProductLedgerAsync(int companyId, int financialYearId, ProductLedgerFilterDto filter);
    }
}
