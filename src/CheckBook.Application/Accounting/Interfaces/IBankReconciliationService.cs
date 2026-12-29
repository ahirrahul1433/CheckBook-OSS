using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.Application.Accounting.DTOs
{
    public class PendingChequeDto
    {
        public int JournalId { get; set; }
        public string VoucherNo { get; set; } = string.Empty;
        public string VoucherType { get; set; } = string.Empty;
        public DateTime VoucherDate { get; set; }
        public string Narration { get; set; } = string.Empty;
        public string? InstrumentNo { get; set; }
        public DateTime? InstrumentDate { get; set; }
        public decimal Amount { get; set; }
    }

    public class ReconcileChequeDto
    {
        public DateTime ClearingDate { get; set; }
    }
}

namespace CheckBook.Application.Accounting.Interfaces
{
    using DTOs;

    public interface IBankReconciliationService
    {
        Task<IEnumerable<PendingChequeDto>> GetPendingChequesAsync(int companyId, int? bankAccountId = null);
        Task ReconcileVoucherAsync(int journalId, int companyId, DateTime clearingDate);
    }
}
