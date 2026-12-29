using System;
using CheckBook.Domain.AI;

namespace CheckBook.Application.AI.DTOs
{
    public class CompanyAiSettingsDto
    {
        public AiProviderType PrimaryProvider { get; set; }
        public bool AllowExternalProvider { get; set; }
        public bool HasApiKey { get; set; }
        public string? ApiKeyMask { get; set; }
        public string? ModelName { get; set; }
        public string? CustomEndpointUrl { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }
    }

    public class UpdateCompanyAiSettingsDto
    {
        public AiProviderType PrimaryProvider { get; set; }
        public bool AllowExternalProvider { get; set; }
        public string? ApiKey { get; set; }
        public bool ClearApiKey { get; set; }
        public string? ModelName { get; set; }
        public string? CustomEndpointUrl { get; set; }
    }
}
