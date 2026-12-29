using System;
using System.Collections.Generic;

namespace CheckBook.Application.Accounting.DTOs
{
    public class OutstandingDto
    {
        public int InvoiceId { get; set; }
        public string InvoiceNo { get; set; } = string.Empty;
        public DateTime InvoiceDate { get; set; }
        public string InvoiceType { get; set; } = string.Empty;
        public int PartyId { get; set; }
        public int AccountId { get; set; }
        public decimal TotalAmount { get; set; }
        public decimal AllocatedAmount { get; set; }
        public decimal OutstandingAmount { get; set; }
    }

    public class BillAgeingDto
    {
        public int InvoiceId { get; set; }
        public string InvoiceNo { get; set; } = string.Empty;
        public DateTime InvoiceDate { get; set; }
        public DateTime? DueDate { get; set; }
        public decimal TotalAmount { get; set; }
        public decimal AllocatedAmount { get; set; }
        public decimal OutstandingAmount { get; set; }
        public int AgeDays { get; set; }
        public string Bucket { get; set; } = "0-30";
    }

    public class PartyAgeingRowDto
    {
        public int PartyId { get; set; }
        public string PartyName { get; set; } = string.Empty;
        public string Area { get; set; } = string.Empty;
        public string MobileNo { get; set; } = string.Empty;
        public decimal Bucket0To30 { get; set; }
        public decimal Bucket31To60 { get; set; }
        public decimal Bucket61To90 { get; set; }
        public decimal Bucket90Plus { get; set; }
        public decimal TotalOutstanding { get; set; }
        public int OldestBillDays { get; set; }
        public List<BillAgeingDto> Bills { get; set; } = new();
    }

    public class OutstandingAgeingReportDto
    {
        public DateTime AsOfDate { get; set; }
        public string Type { get; set; } = "Customer";
        public decimal TotalOutstanding { get; set; }
        public decimal Total0To30 { get; set; }
        public decimal Total31To60 { get; set; }
        public decimal Total61To90 { get; set; }
        public decimal Total90Plus { get; set; }
        public List<string> AvailableAreas { get; set; } = new();
        public List<PartyAgeingRowDto> Parties { get; set; } = new();
    }
}
