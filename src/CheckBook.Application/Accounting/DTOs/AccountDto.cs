using System;
using System.ComponentModel.DataAnnotations;

namespace CheckBook.Application.Accounting.DTOs
{
    public class AccountDto
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int? ParentAccountId { get; set; }
        public string AccountCode { get; set; } = string.Empty;
        public string AccountName { get; set; } = string.Empty;
        public string AccountGroup { get; set; } = string.Empty;
        public bool IsSystem { get; set; }
        public bool IsActive { get; set; }
        public decimal OpeningBalance { get; set; }
        public string OpeningBalanceType { get; set; } = "Dr";
        public string Nature { get; set; } = string.Empty;
        public DateTime? OpeningBalanceDate { get; set; }
    }

    public class AccountCreateDto
    {
        public int? ParentAccountId { get; set; }

        [MaxLength(50)]
        public string AccountCode { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string AccountName { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string AccountGroup { get; set; } = string.Empty;

        public string Nature { get; set; } = "Debit";
        public decimal OpeningBalance { get; set; }
        public string OpeningBalanceType { get; set; } = "Dr";
        public DateTime? OpeningBalanceDate { get; set; }
    }

    public class AccountUpdateDto
    {
        [MaxLength(50)]
        public string AccountCode { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string AccountName { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string AccountGroup { get; set; } = string.Empty;

        public bool IsActive { get; set; } = true;
        public DateTime? OpeningBalanceDate { get; set; }
    }

    public class AccountGroupDto
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public string GroupName { get; set; } = string.Empty;
        public string Nature { get; set; } = "Asset";
        public string ParentGroupName { get; set; } = string.Empty;
        public bool IsSystem { get; set; }
        public bool IsActive { get; set; } = true;
        public int LinkedAccountCount { get; set; }
    }

    public class AccountGroupCreateUpdateDto
    {
        [Required]
        [MaxLength(100)]
        public string GroupName { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string Nature { get; set; } = "Asset";

        [MaxLength(100)]
        public string ParentGroupName { get; set; } = string.Empty;
    }
}
