using System.ComponentModel.DataAnnotations;
using System;

namespace CheckBook.Application.Accounting.DTOs
{
    public class FinancialYearDto
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public string YearName { get; set; } = string.Empty;
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public bool IsCurrent { get; set; }
        public bool IsClosed { get; set; }
        public DateTime? LastLockedDate { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class FinancialYearCreateUpdateDto
    {
        [Required]
        public string YearName { get; set; } = string.Empty;

        [Required]
        public DateTime StartDate { get; set; }

        [Required]
        public DateTime EndDate { get; set; }

        public bool IsCurrent { get; set; }
    }
}
