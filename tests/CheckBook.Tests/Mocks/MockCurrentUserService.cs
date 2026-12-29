using CheckBook.Domain.Common;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Application.Security.Interfaces;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Inventory.Services;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Security.Services;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Common.Exceptions;

namespace CheckBook.Tests
{
    public class MockCurrentUserService : IExecutionContext
    {
        public int CompanyId { get; set; } = 1;
        public string Username { get; set; } = "TestUser";
        public string Role { get; set; } = "Admin";
        
        public int? TenantId => CompanyId;
        public int? ActorId => 1;
        public ActorType Type => ActorType.User;
        public bool IsAuthenticated => true;

        public void Initialize(int? t, int? a, ActorType typ, string u, string r, bool i) {}
    }
}





