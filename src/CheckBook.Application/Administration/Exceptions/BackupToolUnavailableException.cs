using System;

namespace CheckBook.Application.Administration.Exceptions
{
    /// <summary>
    /// Thrown when required PostgreSQL client utilities (pg_dump, pg_restore, psql)
    /// are missing or incompatible with the target PostgreSQL server version.
    /// </summary>
    public class BackupToolUnavailableException : Exception
    {
        public BackupToolUnavailableException(string message) : base(message)
        {
        }

        public BackupToolUnavailableException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
