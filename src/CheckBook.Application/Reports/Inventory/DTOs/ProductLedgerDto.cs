namespace CheckBook.Application.Reports.Inventory.DTOs
{
    /// <summary>
    /// Product ledger report: inward/outward movements per product over a period.
    /// </summary>
    public class ProductLedgerFilterDto
    {
        public int ProductId { get; set; }
        public DateTime From { get; set; }
        public DateTime To { get; set; }
    }

    public class ProductLedgerRowDto
    {
        public DateTime Date { get; set; }
        public string DocumentType { get; set; } = string.Empty;
        public string DocumentNo { get; set; } = string.Empty;
        public string Particulars { get; set; } = string.Empty;
        public decimal InwardQty { get; set; }
        public decimal OutwardQty { get; set; }
        public decimal StockBalance { get; set; }
        public decimal CostPrice { get; set; }
        public decimal StockValue { get; set; }
    }

    public class ProductLedgerDto
    {
        public int ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public decimal OpeningStock { get; set; }
        public decimal ClosingStock { get; set; }
        public decimal ClosingValue { get; set; }
        public List<ProductLedgerRowDto> Rows { get; set; } = new();
    }
}
