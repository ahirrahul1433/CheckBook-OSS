using System.Threading.Tasks;

namespace CheckBook.Application.Accounting.Interfaces
{
    public interface IFinancialYearSeedService
    {
        Task SeedDefaultFinancialYearAsync(int companyId);
    }
}
