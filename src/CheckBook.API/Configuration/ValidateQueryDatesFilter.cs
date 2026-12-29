using CheckBook.Infrastructure.Common.Helpers;
using Microsoft.AspNetCore.Mvc.Filters;
using System;

namespace CheckBook.API.Configuration
{
    /// <summary>
    /// Validates incoming DateTime / DateTime? action arguments on API requests
    /// so malformed query dates (e.g. fromDate=0001-01-01 or year &lt; 1990 / &gt; 2100)
    /// return a clean HTTP 400 validation error before reaching query execution.
    /// </summary>
    public sealed class ValidateQueryDatesFilter : IActionFilter
    {
        public void OnActionExecuting(ActionExecutingContext context)
        {
            DateTime? fromDate = null;
            DateTime? toDate = null;

            foreach (var (key, value) in context.ActionArguments)
            {
                if (value is DateTime dt)
                {
                    DateValidationHelper.ValidateRequiredDate(dt, key);
                    if (key.Equals("fromDate", StringComparison.OrdinalIgnoreCase)) fromDate = dt;
                    if (key.Equals("toDate", StringComparison.OrdinalIgnoreCase)) toDate = dt;
                }
            }

            if (fromDate.HasValue && toDate.HasValue)
            {
                DateValidationHelper.ValidateDateRange(fromDate, toDate);
            }
        }

        public void OnActionExecuted(ActionExecutedContext context)
        {
        }
    }
}
