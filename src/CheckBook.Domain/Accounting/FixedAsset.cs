using System;
using System.ComponentModel.DataAnnotations;
using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;

namespace CheckBook.Domain.Accounting
{
    /// <summary>
    /// Represents a Fixed Asset block item for Indian Income Tax WDV depreciation tracking.
    /// </summary>
    public class FixedAsset : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }

        [MaxLength(150)]
        public string AssetName { get; set; } = string.Empty;

        /// <summary>
        /// Asset block classification: Furniture10, PlantMachinery15, Computers40, Buildings10.
        /// </summary>
        [MaxLength(40)]
        public string AssetBlock { get; set; } = "PlantMachinery15";

        public decimal DepreciationRate { get; set; } = 15m;
        public DateTime PurchaseDate { get; set; }
        public decimal PurchaseCost { get; set; }
        public decimal AccumulatedDepreciation { get; set; }
        public decimal WrittenDownValue { get; set; }

        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }

        public Company? Company { get; set; }
    }
}
