using CheckBook.Domain.Audit;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Common.Helpers
{
    internal static partial class DocumentAuditAndNumberHelper
    {
        [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9/_-]{0,49}$")]
        private static partial Regex SafeDocumentNumberRegex();

        public static string ValidateAndNormalizeDocumentNumber(string? rawNumber, string label, bool disallowDraft = false)
        {
            var trimmed = rawNumber?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(trimmed))
                throw new ArgumentException($"{label} cannot be empty.");

            if (disallowDraft && string.Equals(trimmed, "DRAFT", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"{label} cannot be 'DRAFT'.");

            if (!SafeDocumentNumberRegex().IsMatch(trimmed))
                throw new ArgumentException($"{label} may only contain letters, digits, '/', '-', and '_' (max 50 characters).");

            return trimmed;
        }

        public static async Task EnsureGstPeriodOpenAsync(
            ApplicationDbContext db,
            int companyId,
            DateTime documentDate,
            string actionLabel)
        {
            var d = DateTime.SpecifyKind(documentDate.Date, DateTimeKind.Utc);
            var closedPeriod = await db.GstPeriods
                .AsNoTracking()
                .FirstOrDefaultAsync(g =>
                    g.CompanyId == companyId &&
                    g.IsClosed &&
                    ((g.Year == d.Year && g.Month == d.Month) || (d >= g.StartDate && d <= g.EndDate)));

            if (closedPeriod != null)
            {
                throw new BusinessException(
                    $"GST Period {closedPeriod.Month:D2}/{closedPeriod.Year} is closed/filed. Cannot {actionLabel} in a closed GST period; please issue a Credit/Debit Note adjustment instead.",
                    "GST_PERIOD_CLOSED",
                    409);
            }
        }

        public static void EnsureCanAudit(string role, string? createdBy, string username)
        {
            if (string.IsNullOrWhiteSpace(username))
                throw new BusinessException("Authenticated username is required for audit action.", "AUDIT_FORBIDDEN", 403);

            bool isAdminOrSuperAdmin =
                string.Equals(role, Roles.SuperAdmin, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(role, Roles.Admin, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(role, "Administrator", StringComparison.OrdinalIgnoreCase);

            if (isAdminOrSuperAdmin)
                return;

            if (string.Equals(role, Roles.Accountant, StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(createdBy) &&
                    string.Equals(createdBy.Trim(), username.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    throw new SelfAuditForbiddenException(
                        "Maker-checker policy: you cannot mark your own bill/voucher as audited. Ask another Accountant, Admin, or SuperAdmin.");
                }
                return;
            }

            throw new BusinessException(
                "Only Accountant (non-creator), Admin, or SuperAdmin users can mark transactions as audited.",
                "AUDIT_FORBIDDEN",
                403);
        }

        public static string ValidateUnlockReason(string? reason, string actionLabel = "Unlock")
        {
            var trimmed = reason?.Trim() ?? string.Empty;
            if (trimmed.Length < 5)
                throw new ArgumentException($"{actionLabel} reason is mandatory and must be at least 5 characters.");
            return trimmed;
        }

        public static void AddAuditLog(
            ApplicationDbContext db,
            int companyId,
            string username,
            string action,
            string entityType,
            int entityId,
            object? oldValues,
            object? newValues)
        {
            db.AuditLogs.Add(new AuditLog
            {
                CompanyId = companyId,
                Username = string.IsNullOrWhiteSpace(username) ? "System" : username.Trim(),
                Action = action,
                EntityType = entityType,
                EntityId = entityId,
                OldValues = oldValues != null ? JsonSerializer.Serialize(oldValues) : null,
                NewValues = newValues != null ? JsonSerializer.Serialize(newValues) : null,
                Timestamp = DateTime.UtcNow
            });
        }
    }
}
