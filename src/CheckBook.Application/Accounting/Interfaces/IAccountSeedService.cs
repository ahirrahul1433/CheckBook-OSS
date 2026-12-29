using System.Threading.Tasks;

namespace CheckBook.Application.Accounting.Interfaces
{
    public interface IAccountSeedService
    {
        Task SeedDefaultAccountsAsync(int companyId);
    }
}
