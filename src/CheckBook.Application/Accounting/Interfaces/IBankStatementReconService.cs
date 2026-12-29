using CheckBook.Application.Accounting.DTOs;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Application.Accounting.Interfaces
{
    public interface IBankStatementReconService
    {
        Task<BankStatementReconPreviewDto> ImportStatementAsync(BankStatementImportRequestDto dto, int companyId, CancellationToken ct = default);
        Task<BankStatementCommitResponseDto> CommitMatchesAsync(BankStatementCommitRequestDto dto, int companyId, string username, CancellationToken ct = default);
    }
}
