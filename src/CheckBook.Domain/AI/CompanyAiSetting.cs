using System;
using CheckBook.Domain.Common;

namespace CheckBook.Domain.AI
{
    /// <summary>
    /// Per-company Bring-Your-Own-Key (BYOK) AI provider configuration.
    /// PostgreSQL concurrency token (xmin) is configured strictly as an EF Core shadow property.
    /// </summary>
    public class CompanyAiSetting : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }

        public AiProviderType PrimaryProvider { get; set; } = AiProviderType.Deterministic;
        public bool AllowExternalProvider { get; set; }
        public string? EncryptedApiKey { get; set; }
        public string? ModelName { get; set; }
        public string? CustomEndpointUrl { get; set; }

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
        public string? UpdatedBy { get; set; }
    }
}
