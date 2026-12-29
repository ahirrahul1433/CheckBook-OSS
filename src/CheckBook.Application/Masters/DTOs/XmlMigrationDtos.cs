using System.Collections.Generic;

namespace CheckBook.Application.Masters.DTOs
{
    public class XmlMigrationRequestDto
    {
        public string? FileName { get; set; }
        public string? XmlContent { get; set; }
        public string? ContentBase64 { get; set; }
        public XmlMigrationPreviewDto? EditedPreview { get; set; }
    }

    public class XmlGroupPreviewDto
    {
        public string Name { get; set; } = string.Empty;
        public string ParentGroup { get; set; } = string.Empty;
        public string Nature { get; set; } = "Asset";
        public bool IsDuplicate { get; set; }
    }

    public class XmlLedgerPreviewDto
    {
        public string Name { get; set; } = string.Empty;
        public string ParentGroup { get; set; } = string.Empty;
        public string Classification { get; set; } = "Account"; // Party | Account
        public string? PartyType { get; set; } // Customer | Supplier | null
        public string Gstin { get; set; } = string.Empty;
        public string Pan { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public string StateCode { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string MobileNo { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public decimal OpeningBalance { get; set; }
        public bool IsDebit { get; set; } = true;
        public bool IsDuplicate { get; set; }
    }

    public class XmlStockItemPreviewDto
    {
        public string Name { get; set; } = string.Empty;
        public string StockGroup { get; set; } = string.Empty;
        public string BaseUnit { get; set; } = "PCS";
        public string HsnCode { get; set; } = string.Empty;
        public decimal GstPercent { get; set; }
        public decimal OpeningQty { get; set; }
        public decimal OpeningRate { get; set; }
        public decimal OpeningValue { get; set; }
        public bool IsDuplicate { get; set; }
    }

    public class XmlMigrationPreviewDto
    {
        public string FileName { get; set; } = "Master.xml";
        public int GroupCount { get; set; }
        public int AccountCount { get; set; }
        public int PartyCount { get; set; }
        public int ProductCount { get; set; }
        public int DuplicateGroups { get; set; }
        public int DuplicateAccounts { get; set; }
        public int DuplicateParties { get; set; }
        public int DuplicateProducts { get; set; }
        public List<XmlGroupPreviewDto> Groups { get; set; } = new();
        public List<XmlLedgerPreviewDto> Ledgers { get; set; } = new();
        public List<XmlStockItemPreviewDto> StockItems { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
    }

    public class XmlMigrationCommitResultDto
    {
        public int ImportedGroups { get; set; }
        public int ImportedAccounts { get; set; }
        public int ImportedParties { get; set; }
        public int ImportedProducts { get; set; }
        public int SkippedDuplicates { get; set; }
        public List<string> Warnings { get; set; } = new();
    }
}
