using CheckBook.Domain.Common;
using System;

namespace CheckBook.Domain.Taxation
{
    public class GstPeriod : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int FinancialYearId { get; set; }
        public int Year { get; set; }
        public int Month { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public bool IsClosed { get; set; }
        public string? ClosedBy { get; set; }
        public DateTime? ClosedAt { get; set; }
    }
}
