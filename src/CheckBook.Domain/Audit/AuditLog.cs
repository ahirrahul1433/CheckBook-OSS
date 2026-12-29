using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;

namespace CheckBook.Domain.Audit
{
    /// <summary>
    /// Immutable audit trail record. Written by ApplicationDbContext.SaveChanges.
    /// Never modified after creation.
    /// </summary>
    public class AuditLog : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }

        public string Username { get; set; } = string.Empty;
        public string ActorId { get; set; } = string.Empty;
        public ActorType ActorType { get; set; }

        public string Action { get; set; } = string.Empty;
        public string EntityType { get; set; } = string.Empty;
        public int EntityId { get; set; }

        public string? OldValues { get; set; }
        public string? NewValues { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;

        // Navigation properties
        public Company? Company { get; set; }
    }
}
