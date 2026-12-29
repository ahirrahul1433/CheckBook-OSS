using System;
using System.Collections.Generic;

namespace CheckBook.Application.Accounting.DTOs
{
    public class AccountingHealthReportDto
    {
        public int CompanyId { get; set; }
        public DateTime AsOfDate { get; set; }
        public int HealthScore { get; set; }
        public int TotalIssues { get; set; }
        public List<HealthCheckCardDto> Checks { get; set; } = [];
    }

    public class HealthCheckCardDto
    {
        public string Key { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Severity { get; set; } = "Ok"; // Ok, Warning, Critical
        public int IssueCount { get; set; }
        public string Summary { get; set; } = string.Empty;
        public List<HealthCheckItemDto> Items { get; set; } = [];
    }

    public class HealthCheckItemDto
    {
        public int EntityId { get; set; }
        public string Label { get; set; } = string.Empty;
        public string Detail { get; set; } = string.Empty;
        public decimal? Amount { get; set; }
        public string RouteKey { get; set; } = string.Empty;
    }
}
