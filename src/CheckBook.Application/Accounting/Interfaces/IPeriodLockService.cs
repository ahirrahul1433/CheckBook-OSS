namespace CheckBook.Application.Accounting.Interfaces
{
    public interface IPeriodLockService
    {
        Task ValidateVoucherDateAsync(int companyId, DateTime date);
    }
}
