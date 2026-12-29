using System.Collections.Generic;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Accounting.DTOs;

namespace CheckBook.Application.Security.DTOs
{
    public class CompanyContextRequestDto
    {
        public int CompanyId { get; set; }
    }

    public class CompanyContextResponseDto
    {
        public CompanyDto Company { get; set; } = null!;
        public FinancialYearDto FinancialYear { get; set; } = null!;
        public string AccessMode { get; set; } = "ReadWrite";
        public string? Token { get; set; }
        public string? RefreshToken { get; set; }
    }
}
