using CheckBook.Infrastructure.Persistence;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Security.DTOs;
using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Security;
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
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Tests
{
    public class MockSequenceService : ISequenceService
    {
        public Task<string> GetNextDocumentNumberAsync(int companyId, int fyId, string docType, string prefix) => Task.FromResult($"{prefix}-123");
    }

    public class MockPeriodLockService : IPeriodLockService
    {
        public Task ValidateVoucherDateAsync(int companyId, System.DateTime voucherDate) => Task.CompletedTask;
    }
}

