using CheckBook.Domain.Common;

namespace CheckBook.Application.Common.Interfaces
{
    /// <summary>
    /// Encapsulates the execution context of the current request, 
    /// providing access to the current tenant (CompanyId), FinancialYearId, and UserId.
    /// This is crucial for enforcing tenant isolation across the application.
    /// </summary>
    public interface IExecutionContext
    {
        int? TenantId { get; }
        int? ActorId { get; }
        ActorType Type { get; }
        string Username { get; }
        string Role { get; }
        bool IsAuthenticated { get; }
        void Initialize(int? tenantId, int? actorId, ActorType type, string username, string role, bool isAuthenticated);
    }
}
