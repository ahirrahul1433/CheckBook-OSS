using System.Threading.Tasks;

namespace CheckBook.Application.Common.Interfaces
{
    public interface ISequenceService
    {
        Task<string> GetNextDocumentNumberAsync(int companyId, int financialYearId, string documentType, string fyShortName = "");
    }
}
