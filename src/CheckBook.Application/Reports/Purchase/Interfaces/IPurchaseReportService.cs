using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.Application.Reports.Purchase.DTOs
{
    public class SupplierWisePurchaseDto
    {
        public int PartyId { get; set; }
        public string PartyName { get; set; } = string.Empty;
        public int InvoiceCount { get; set; }
        public decimal TotalGrossAmount { get; set; }
        public decimal TotalDiscount { get; set; }
        public decimal TotalTaxAmount { get; set; }
        public decimal TotalNetAmount { get; set; }
    }

    public class ProductWisePurchaseDto
    {
        public int ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public decimal TotalQuantity { get; set; }
        public decimal TotalPurchaseValue { get; set; }
    }

    public class PurchaseSummaryDto
    {
        public DateTime Date { get; set; }
        public int InvoiceCount { get; set; }
        public decimal TotalGrossAmount { get; set; }
        public decimal TotalDiscount { get; set; }
        public decimal TotalTaxAmount { get; set; }
        public decimal TotalNetAmount { get; set; }
    }

    public class PurchaseTaxSummaryDto
    {
        public string TaxType { get; set; } = string.Empty;
        public decimal TotalTaxAmount { get; set; }
    }
}

namespace CheckBook.Application.Reports.Purchase.Interfaces
{
    using DTOs;

    public interface IPurchaseReportService
    {
        Task<IEnumerable<SupplierWisePurchaseDto>> GetSupplierWisePurchaseAsync(int companyId, DateTime fromDate, DateTime toDate);
        Task<IEnumerable<ProductWisePurchaseDto>> GetProductWisePurchaseAsync(int companyId, DateTime fromDate, DateTime toDate);
        Task<IEnumerable<PurchaseSummaryDto>> GetPurchaseSummaryAsync(int companyId, DateTime fromDate, DateTime toDate, string groupBy = "Day");
        Task<IEnumerable<PurchaseTaxSummaryDto>> GetTaxSummaryAsync(int companyId, DateTime fromDate, DateTime toDate);
    }
}
