namespace CheckBook.Application.Reports.Accounting.DTOs
{
    public class ProfitAndLossAccountRowDto
    {
        public int AccountId { get; set; }
        public string AccountName { get; set; } = string.Empty;
        public decimal Amount { get; set; }
    }

    public class ProfitAndLossGroupDto
    {
        public string GroupName { get; set; } = string.Empty;
        public decimal TotalAmount { get; set; }
        public List<ProfitAndLossAccountRowDto> Accounts { get; set; } = new();
    }

    public class ProfitAndLossReportDto
    {
        public List<ProfitAndLossGroupDto> DirectIncomes { get; set; } = new();
        public List<ProfitAndLossGroupDto> DirectExpenses { get; set; } = new();
        public decimal TotalDirectIncome { get; set; }
        public decimal TotalDirectExpense { get; set; }
        public decimal GrossProfit { get; set; }
        public decimal GrossLoss { get; set; }
        public List<ProfitAndLossGroupDto> IndirectIncomes { get; set; } = new();
        public List<ProfitAndLossGroupDto> IndirectExpenses { get; set; } = new();
        public decimal TotalIndirectIncome { get; set; }
        public decimal TotalIndirectExpense { get; set; }
        public decimal NetProfit { get; set; }
        public decimal NetLoss { get; set; }
    }
}
