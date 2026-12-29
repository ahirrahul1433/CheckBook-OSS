namespace CheckBook.Domain.Common
{
    /// <summary>
    /// Marker interface ensuring every entity belongs to a tenant (Company).
    /// Enforced globally via EF query filters and SaveChanges tenant invariant checks.
    /// </summary>
    public interface ITenantEntity
    {
        int? CompanyId { get; set; }
    }
}
