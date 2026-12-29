using System;
using System.Collections.Generic;

namespace CheckBook.Domain.Common
{
    public static class Roles
    {
        public const string SuperAdmin = "SuperAdmin";
        public const string Admin = "Admin";
        public const string Accountant = "Accountant";
        public const string Operator = "Operator";
        public const string Viewer = "Viewer";

        public static readonly IReadOnlyList<string> All =
        [
            SuperAdmin,
            Admin,
            Accountant,
            Operator,
            Viewer
        ];

        public static bool TryNormalize(string? rawRole, out string canonicalRole)
        {
            if (!string.IsNullOrWhiteSpace(rawRole))
            {
                var trimmed = rawRole.Trim();
                foreach (var role in All)
                {
                    if (string.Equals(trimmed, role, StringComparison.OrdinalIgnoreCase))
                    {
                        canonicalRole = role;
                        return true;
                    }
                }
            }

            canonicalRole = string.Empty;
            return false;
        }
    }
}
