using System;

namespace CheckBook.Infrastructure.Common.Helpers
{
    /// <summary>
    /// Normalizes incoming report and ledger date parameters to UTC so Npgsql
    /// timestamp-with-time-zone queries never receive Local or Unspecified DateTime values.
    /// </summary>
    internal static class UtcDateRange
    {
        public static DateTime ToUtcStart(DateTime dt)
        {
            if (dt.TimeOfDay == TimeSpan.Zero)
                return DateTime.SpecifyKind(dt.Date, DateTimeKind.Utc);

            return dt.Kind switch
            {
                DateTimeKind.Utc => dt,
                DateTimeKind.Local => dt.ToUniversalTime(),
                _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
            };
        }

        public static DateTime ToUtcEnd(DateTime dt)
        {
            if (dt.TimeOfDay == TimeSpan.Zero)
                return DateTime.SpecifyKind(dt.Date.AddDays(1).AddTicks(-1), DateTimeKind.Utc);

            return dt.Kind switch
            {
                DateTimeKind.Utc => dt,
                DateTimeKind.Local => dt.ToUniversalTime(),
                _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
            };
        }

        public static DateTime MonthStartUtc(DateTime dt) =>
            new(dt.Year, dt.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        public static DateTime DayStartUtc(DateTime dt) =>
            DateTime.SpecifyKind(dt.Date, DateTimeKind.Utc);
    }
}
