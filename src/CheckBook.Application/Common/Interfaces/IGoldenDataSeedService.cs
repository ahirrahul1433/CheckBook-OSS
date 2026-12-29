using System.Threading.Tasks;

namespace CheckBook.Application.Common.Interfaces
{
    public interface IGoldenDataSeedService
    {
        Task SeedGoldenDataAsync(int companyId);
    }
}
