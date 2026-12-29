using System;

namespace CheckBook.Infrastructure.Common.Helpers
{
    internal enum PnlBucket
    {
        None = 0,
        DirectIncome,
        DirectExpense,
        IndirectIncome,
        IndirectExpense
    }

    internal static class AccountingGroupHelper
    {
        /// <summary>
        /// Single source of truth for classifying whether an account group belongs to Profit &amp; Loss
        /// so BalanceSheetService, ProfitAndLossService, and FY carry-forward never diverge.
        /// </summary>
        public static bool IsPnLGroup(string? group)
        {
            return ClassifyPnLGroup(group) != PnlBucket.None;
        }

        public static bool IsPnLGroup(string? group, string? nature, string? parentGroupName = null)
        {
            return ClassifyPnLGroup(group, nature, parentGroupName) != PnlBucket.None;
        }

        public static PnlBucket ClassifyPnLGroup(string? group)
        {
            return ClassifyPnLGroup(group, null, null);
        }

        public static PnlBucket ClassifyPnLGroup(string? group, string? nature, string? parentGroupName = null)
        {
            if (!string.IsNullOrWhiteSpace(nature))
            {
                var natureTrimmed = nature.Trim();
                if (string.Equals(natureTrimmed, "Asset", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(natureTrimmed, "Liability", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(natureTrimmed, "Equity", StringComparison.OrdinalIgnoreCase))
                {
                    return PnlBucket.None;
                }

                var groupLower = (group ?? string.Empty).Trim().ToLowerInvariant();
                var parentLower = (parentGroupName ?? string.Empty).Trim().ToLowerInvariant();

                if (string.Equals(natureTrimmed, "Expense", StringComparison.OrdinalIgnoreCase))
                {
                    if ((parentLower.Contains("direct") && !parentLower.Contains("indirect")) ||
                        parentLower.Contains("purchase") ||
                        (groupLower.Contains("direct") && !groupLower.Contains("indirect")) ||
                        groupLower.Contains("purchase"))
                    {
                        return PnlBucket.DirectExpense;
                    }

                    return PnlBucket.IndirectExpense;
                }

                if (string.Equals(natureTrimmed, "Income", StringComparison.OrdinalIgnoreCase))
                {
                    if ((parentLower.Contains("direct") && !parentLower.Contains("indirect")) ||
                        parentLower.Contains("sales") ||
                        (groupLower.Contains("direct") && !groupLower.Contains("indirect")) ||
                        groupLower.Contains("sales"))
                    {
                        return PnlBucket.DirectIncome;
                    }

                    return PnlBucket.IndirectIncome;
                }
            }

            if (string.IsNullOrWhiteSpace(group))
                return PnlBucket.None;

            var lower = group.Trim().ToLowerInvariant();
            bool isPnl = lower.Contains("income") ||
                         lower.Contains("expense") ||
                         lower.Contains("sales") ||
                         lower.Contains("purchase") ||
                         lower.Contains("remuneration");

            if (!isPnl)
                return PnlBucket.None;

            if ((lower.Contains("direct") && !lower.Contains("indirect") && lower.Contains("expense")) || lower.Contains("purchase"))
                return PnlBucket.DirectExpense;

            if ((lower.Contains("direct") && !lower.Contains("indirect") && lower.Contains("income")) || lower.Contains("sales"))
                return PnlBucket.DirectIncome;

            if (lower.Contains("expense") || lower.Contains("remuneration"))
                return PnlBucket.IndirectExpense;

            return PnlBucket.IndirectIncome;
        }
    }
}
