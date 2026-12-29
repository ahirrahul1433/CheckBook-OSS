using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;

namespace CheckBook.Infrastructure.Audit
{
    public static class ChangeTrackerHelper
    {
        private static readonly HashSet<string> IgnoredFields = new(System.StringComparer.OrdinalIgnoreCase)
        {
            "UpdatedAt",
            "CreatedAt",
            "UpdatedBy",
            "CreatedBy",
            "RowVersion",
            "xmin",
            "PasswordHash",
            "EncryptedApiKey",
            "EncryptedRefreshToken",
            "FileContent",
            "Xml"
        };

        public static (object OldValues, object NewValues) GetChanges(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry)
        {
            var oldValues = new Dictionary<string, object?>();
            var newValues = new Dictionary<string, object?>();

            foreach (var property in entry.Properties)
            {
                if (property.IsModified && !IgnoredFields.Contains(property.Metadata.Name))
                {
                    oldValues[property.Metadata.Name] = property.OriginalValue;
                    newValues[property.Metadata.Name] = property.CurrentValue;
                }
            }

            return (oldValues, newValues);
        }
    }
}

