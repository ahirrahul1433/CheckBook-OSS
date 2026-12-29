using CheckBook.Application.Administration.DTOs;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Application.Administration.Interfaces
{
    public interface ICompanyBackupService
    {
        Task<(byte[] ZipBytes, string FileName)> ExportCompanyZipAsync(
            int companyId,
            CancellationToken ct = default);

        Task<CompanyRestoreResultDto> RestoreCompanyZipAsync(
            Stream zipStream,
            CompanyRestoreMode mode,
            int? targetCompanyId,
            string? overrideCompanyName,
            CancellationToken ct = default);
    }
}
