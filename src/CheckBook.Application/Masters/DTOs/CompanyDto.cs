using CheckBook.Application.Accounting.DTOs;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace CheckBook.Application.Masters.DTOs
{
    public class CompanyDto
    {
        public int Id { get; set; }
        public string CompanyName { get; set; } = string.Empty;
        public string CompanyCode { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string PinCode { get; set; } = string.Empty;
        public string PAN { get; set; } = string.Empty;
        public string OwnerName { get; set; } = string.Empty;
        public string MobileNo { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string GSTNo { get; set; } = string.Empty;
        public string StateCode { get; set; } = string.Empty;
        public string? UpiId { get; set; }
        public string Timezone { get; set; } = "Asia/Kolkata";
        public CheckBook.Domain.Taxation.RegistrationType RegistrationType { get; set; }
        public string BusinessType { get; set; } = "Proprietorship";
        public bool IsActive { get; set; }
        public List<AccountDto> Accounts { get; set; } = [];
    }

    public class CompanyCreateDto
    {
        public string CompanyName { get; set; } = string.Empty;
        public string CompanyCode { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string PinCode { get; set; } = string.Empty;
        public string PAN { get; set; } = string.Empty;
        public string OwnerName { get; set; } = string.Empty;
        public string MobileNo { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string GSTNo { get; set; } = string.Empty;
        public string StateCode { get; set; } = string.Empty;
        public string? UpiId { get; set; }
        public string Timezone { get; set; } = "Asia/Kolkata";
        public CheckBook.Domain.Taxation.RegistrationType RegistrationType { get; set; }
        [Required, MaxLength(30)]
        public string BusinessType { get; set; } = "Proprietorship";
        public string? FinancialYearName { get; set; }
        public System.DateTime? FinancialYearStartDate { get; set; }
        public System.DateTime? FinancialYearEndDate { get; set; }
    }
}
