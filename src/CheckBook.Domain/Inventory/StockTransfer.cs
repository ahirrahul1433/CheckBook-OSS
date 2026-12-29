using CheckBook.Domain.Common;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Masters;
using System;
using System.Collections.Generic;

namespace CheckBook.Domain.Inventory
{
    public class StockTransfer : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int FinancialYearId { get; set; }
        
        public string TransferNo { get; set; } = string.Empty;
        public DateTime TransferDate { get; set; }
        public string Remarks { get; set; } = string.Empty;
        
        public string Status { get; set; } = "Draft"; 
        
        public string TransferType { get; set; } = "Normal";
        public int? ReversalOfTransferId { get; set; }
        public StockTransfer? ReversalOfTransfer { get; set; }

        // PostgreSQL concurrency token (xmin) is configured as an EF Core shadow property.

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string? CreatedBy { get; set; }
        
        public Company? Company { get; set; }
        public FinancialYear? FinancialYear { get; set; }
        public ICollection<StockTransferLine>? Lines { get; set; }
    }
}
