using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.Application.Reports.Sales.DTOs
{
    public class CustomerWiseSalesDto
    {
        public int PartyId { get; set; }
        public string PartyName { get; set; } = string.Empty;
        public int InvoiceCount { get; set; }
        public decimal TotalGrossAmount { get; set; }
        public decimal TotalDiscount { get; set; }
        public decimal TotalTaxAmount { get; set; }
        public decimal TotalNetAmount { get; set; }
    }

    public class ProductWiseSalesDto
    {
        public int ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public decimal TotalQuantity { get; set; }
        public decimal TotalSalesValue { get; set; }
    }

    public class SalesSummaryDto
    {
        public DateTime Date { get; set; }
        public int InvoiceCount { get; set; }
        public decimal TotalGrossAmount { get; set; }
        public decimal TotalDiscount { get; set; }
        public decimal TotalTaxAmount { get; set; }
        public decimal TotalNetAmount { get; set; }
    }

    public class TaxSummaryDto
    {
        public string TaxType { get; set; } = string.Empty;
        public decimal TotalTaxAmount { get; set; }
    }

    public class RouteLoadingItemDto
    {
        public int ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public decimal UnitsPerBox { get; set; } = 1;
        public decimal TotalQty { get; set; }
        public decimal TotalFreeQty { get; set; }
        public int TotalBoxes { get; set; }
        public decimal RemainingPcs { get; set; }
    }

    public class RouteCollectionRowDto
    {
        public int PartyId { get; set; }
        public string PartyName { get; set; } = string.Empty;
        public string ContactPerson { get; set; } = string.Empty;
        public string Area { get; set; } = string.Empty;
        public string? City { get; set; }
        public string MobileNo { get; set; } = string.Empty;
        public decimal PreviousBalance { get; set; }
        public decimal PeriodSales { get; set; }
        public decimal TotalReceivable { get; set; }
        public int InvoiceCount { get; set; }
    }

    public class RouteSheetDto
    {
        public List<string> AvailableAreas { get; set; } = new();
        public List<RouteLoadingItemDto> LoadingItems { get; set; } = new();
        public List<RouteCollectionRowDto> CollectionRows { get; set; } = new();
    }
}

namespace CheckBook.Application.Reports.Sales.Interfaces
{
    using DTOs;
    
    public interface ISalesReportService
    {
        Task<IEnumerable<CustomerWiseSalesDto>> GetCustomerWiseSalesAsync(int companyId, DateTime fromDate, DateTime toDate);
        Task<IEnumerable<ProductWiseSalesDto>> GetProductWiseSalesAsync(int companyId, DateTime fromDate, DateTime toDate);
        Task<IEnumerable<SalesSummaryDto>> GetSalesSummaryAsync(int companyId, DateTime fromDate, DateTime toDate, string groupBy = "Day");
        Task<IEnumerable<TaxSummaryDto>> GetTaxSummaryAsync(int companyId, DateTime fromDate, DateTime toDate);
        Task<RouteSheetDto> GetRouteSheetAsync(int companyId, string? area, DateTime fromDate, DateTime toDate);
    }
}
