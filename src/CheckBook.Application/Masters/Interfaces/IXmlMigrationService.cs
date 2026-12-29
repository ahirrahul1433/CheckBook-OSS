using CheckBook.Application.Masters.DTOs;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Application.Masters.Interfaces
{
    public interface IXmlMigrationService
    {
        Task<XmlMigrationPreviewDto> ParseXmlAsync(int companyId, XmlMigrationRequestDto request, CancellationToken ct = default);
        Task<XmlMigrationCommitResultDto> CommitXmlAsync(int companyId, string username, XmlMigrationRequestDto request, CancellationToken ct = default);
    }
}
