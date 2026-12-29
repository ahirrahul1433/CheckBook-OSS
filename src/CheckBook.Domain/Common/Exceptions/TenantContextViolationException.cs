namespace CheckBook.Domain.Common.Exceptions
{
    /// <summary>
    /// Thrown when a cross-tenant data access attempt is detected.
    /// This is a critical security violation.
    /// </summary>
    public class TenantContextViolationException : Exception
    {
        public TenantContextViolationException(string message) : base(message) { }
    }
}
