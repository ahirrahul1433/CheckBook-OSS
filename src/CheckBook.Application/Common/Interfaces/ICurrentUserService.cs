namespace CheckBook.Application.Common.Interfaces
{
    /// <summary>
    /// Reads current user info from the active HTTP context claims.
    /// Use IExecutionContext for business logic. Use ICurrentUserService only in infrastructure.
    /// </summary>
    public interface ICurrentUserService
    {
        int CompanyId { get; }
        string Username { get; }
        string Role { get; }
    }
}
