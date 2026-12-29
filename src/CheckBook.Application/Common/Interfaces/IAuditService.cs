using CheckBook.Domain.Audit;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.Application.Common.Interfaces
{
    /// <summary>
    /// Provides audit logging capabilities to track user actions and system events.
    /// Used for security, compliance, and debugging purposes.
    /// </summary>
    public interface IAuditService
    {
        Task<List<AuditLog>> GetByEntityAsync(int companyId, string entityType, int entityId);
        Task<List<AuditLog>> GetByCompanyAsync(int companyId, DateTime? from, DateTime? to, int page, int pageSize);
    }
}
