using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Common.Helpers
{
    /// <summary>
    /// Resolves and validates the target warehouse for stock-affecting transactions:
    /// - Explicit WarehouseId -> must exist, belong to company, and be active.
    /// - Omitted/0 WarehouseId with 1 active warehouse -> auto-selects it.
    /// - Omitted/0 WarehouseId with 0 active warehouses -> throws ValidationException (HTTP 400).
    /// - Omitted/0 WarehouseId with >1 active warehouses -> throws ValidationException (HTTP 400).
    /// </summary>
    internal static class WarehouseResolutionHelper
    {
        public static async Task<int> ResolveWarehouseIdAsync(
            ApplicationDbContext context,
            int companyId,
            int? requestedWarehouseId)
        {
            if (requestedWarehouseId.HasValue && requestedWarehouseId.Value > 0)
            {
                var explicitWh = await context.Warehouses
                    .AsNoTracking()
                    .FirstOrDefaultAsync(w =>
                        w.Id == requestedWarehouseId.Value &&
                        w.CompanyId == companyId &&
                        w.IsActive);

                if (explicitWh == null)
                {
                    throw new ValidationException(
                        "Selected warehouse does not exist, is inactive, or belongs to another company.");
                }

                return explicitWh.Id;
            }

            var activeIds = await context.Warehouses
                .AsNoTracking()
                .Where(w => w.CompanyId == companyId && w.IsActive)
                .OrderBy(w => w.Id)
                .Select(w => w.Id)
                .Take(2)
                .ToListAsync();

            if (activeIds.Count == 0)
            {
                throw new ValidationException(
                    "No active warehouse configured for this company. Stock transaction cannot be posted.");
            }

            if (activeIds.Count > 1)
            {
                throw new ValidationException(
                    "Multiple active warehouses exist for this company. Please select a warehouse explicitly.");
            }

            return activeIds[0];
        }
    }
}
