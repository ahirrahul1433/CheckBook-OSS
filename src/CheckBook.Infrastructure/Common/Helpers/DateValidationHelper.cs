using CheckBook.Domain.Common.Exceptions;
using System;

namespace CheckBook.Infrastructure.Common.Helpers
{
    /// <summary>
    /// Validates incoming transaction and query dates so out-of-range or default
    /// values (e.g., DateTime.MinValue, year &lt; 1990 or &gt; 2100) fail cleanly with HTTP 400.
    /// </summary>
    public static class DateValidationHelper
    {
        public const int MinYear = 1990;
        public const int MaxYear = 2100;

        public static void ValidateRequiredDate(DateTime date, string fieldName)
        {
            if (date == default || date.Year < MinYear || date.Year > MaxYear)
            {
                throw new ValidationException(
                    $"{fieldName} is invalid or out of supported range ({MinYear}-{MaxYear}).");
            }
        }

        public static void ValidateOptionalDate(DateTime? date, string fieldName)
        {
            if (date.HasValue)
            {
                ValidateRequiredDate(date.Value, fieldName);
            }
        }

        public static void ValidateDateRange(DateTime? fromDate, DateTime? toDate, string fromLabel = "fromDate", string toLabel = "toDate")
        {
            ValidateOptionalDate(fromDate, fromLabel);
            ValidateOptionalDate(toDate, toLabel);

            if (fromDate.HasValue && toDate.HasValue && fromDate.Value.Date > toDate.Value.Date)
            {
                throw new ValidationException($"{fromLabel} cannot be later than {toLabel}.");
            }
        }
    }
}
