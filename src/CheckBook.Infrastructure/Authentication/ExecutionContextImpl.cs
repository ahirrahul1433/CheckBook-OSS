using CheckBook.Domain.Common;
using CheckBook.Application.Common.Interfaces;


namespace CheckBook.Infrastructure.Authentication
{
    /// <summary>
    /// Scoped implementation of IExecutionContext.
    /// Initialized once per HTTP request by ExecutionContextMiddleware.
    /// Immutable after initialization (throws on re-initialize).
    /// </summary>
    public class ExecutionContextImpl : IExecutionContext
    {
        private bool _isInitialized = false;

        public int? TenantId { get; private set; }
        public int? ActorId { get; private set; }
        public ActorType Type { get; private set; }
        public string Username { get; private set; } = string.Empty;
        public string Role { get; private set; } = string.Empty;
        public bool IsAuthenticated { get; private set; }

        public void Initialize(int? tenantId, int? actorId, ActorType type, string username, string role, bool isAuthenticated)
        {
            if (_isInitialized)
            {
                throw new InvalidOperationException("ExecutionContext is already initialized and is immutable.");
            }

            TenantId = tenantId;
            ActorId = actorId;
            Type = type;
            Username = username;
            Role = role;
            IsAuthenticated = isAuthenticated;

            _isInitialized = true;
        }
    }
}


