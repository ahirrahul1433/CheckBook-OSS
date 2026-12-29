using System;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Domain.Accounting;

namespace CheckBook.Application.Accounting.Interfaces
{
    public sealed record OpeningBalancePostingRequest(
        int CompanyId,
        int TargetAccountId,
        string TargetName,
        AccountNature AccountNature,
        string BaseVoucherNo,
        decimal OpeningBalance,
        string? OpeningBalanceType,
        DateTime? OpeningDate,
        bool RequireExplicitOpeningDate = false,
        string? Username = null,
        string ReversalReason = "Opening balance updated");

    public sealed record OpeningBalancePostingResult(
        decimal DebitPosted,
        decimal CreditPosted,
        int? JournalId,
        int? FinancialYearId);

    public sealed record NormalizedOpeningBalance(
        decimal Amount,
        string DrCr,
        bool IsDebit);

    public interface IOpeningBalancePostingService
    {
        NormalizedOpeningBalance NormalizeOpeningBalance(
            decimal amount,
            string? explicitDrCr,
            AccountNature accountNature);

        Task<(FinancialYear? FinancialYear, DateTime UtcEffectiveDate)> ValidateOpeningDateAsync(
            int companyId,
            DateTime? openingDate,
            bool requireExplicitDate,
            CancellationToken ct = default);

        Task<Account> GetOrCreateOpeningBalanceEquityAccountAsync(
            int companyId,
            CancellationToken ct = default);

        Task<OpeningBalancePostingResult> SyncOpeningBalanceAsync(
            OpeningBalancePostingRequest request,
            CancellationToken ct = default);
    }
}
