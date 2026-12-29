using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Application.Common.Interfaces
{
    public interface IDemoCompanySeedService
    {
        Task<bool> SeedDemoCompanyAsync(CancellationToken ct = default);
    }
}
