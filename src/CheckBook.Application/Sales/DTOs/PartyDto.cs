using System;

namespace CheckBook.Application.Sales.DTOs
{
    public class PartyDto
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int AccountId { get; set; }
        public string PartyName { get; set; } = string.Empty;
        public string PartyType { get; set; } = string.Empty;
        public string MobileNo { get; set; } = string.Empty;
        public string GSTIN { get; set; } = string.Empty;
        public CheckBook.Domain.Taxation.RegistrationType RegistrationType { get; set; }
        public decimal CreditLimit { get; set; }
        public int CreditDays { get; set; }
        public decimal OpeningBalance { get; set; }
        public string? City { get; set; }
        public string Email { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string ContactPerson { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public string StateCode { get; set; } = string.Empty;
        public string Pincode { get; set; } = string.Empty;
        public string PAN { get; set; } = string.Empty;
        public string Area { get; set; } = string.Empty;
        public string AccountGroup { get; set; } = string.Empty;
        public string OpeningBalanceType { get; set; } = "Dr";
        public DateTime? OpeningBalanceDate { get; set; }
    }

    public class PartyBalanceDto
    {
        public int PartyId { get; set; }
        public int AccountId { get; set; }
        public decimal ClosingBalance { get; set; }
        public string BalanceType { get; set; } = "DB";
        public string? City { get; set; }
    }

    public class PartyCreateDto
    {
        public int? CompanyId { get; set; }
        public string PartyName { get; set; } = string.Empty;
        public string PartyType { get; set; } = string.Empty;
        public string MobileNo { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string GSTIN { get; set; } = string.Empty;
        public CheckBook.Domain.Taxation.RegistrationType RegistrationType { get; set; }
        public decimal CreditLimit { get; set; }
        public int CreditDays { get; set; }
        public decimal OpeningBalance { get; set; }
        public string ContactPerson { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public string StateCode { get; set; } = string.Empty;
        public string? City { get; set; }
        public string Pincode { get; set; } = string.Empty;
        public string PAN { get; set; } = string.Empty;
        public string Area { get; set; } = string.Empty;
        public string AccountGroup { get; set; } = string.Empty;
        public string OpeningBalanceType { get; set; } = string.Empty;
        public DateTime? OpeningBalanceDate { get; set; }
    }
}
