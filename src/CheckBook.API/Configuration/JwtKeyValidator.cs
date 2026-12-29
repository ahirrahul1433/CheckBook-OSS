using System;

namespace CheckBook.API.Configuration
{
    /// <summary>
    /// Rejects missing, short, or placeholder JWT signing keys at application startup.
    /// </summary>
    public static class JwtKeyValidator
    {
        public const int MinimumKeyLength = 32;

        public static string ValidateAndGetKey(string? jwtKey)
        {
            if (string.IsNullOrWhiteSpace(jwtKey) ||
                jwtKey.Contains("CHANGE_ME", StringComparison.OrdinalIgnoreCase) ||
                jwtKey.Contains("__OVERRIDDEN_BY_ENV__", StringComparison.OrdinalIgnoreCase) ||
                jwtKey.Length < MinimumKeyLength)
            {
                throw new InvalidOperationException(
                    $"Jwt:Key must be configured with a strong secret (at least {MinimumKeyLength} characters, without placeholder values).");
            }

            return jwtKey;
        }
    }
}
