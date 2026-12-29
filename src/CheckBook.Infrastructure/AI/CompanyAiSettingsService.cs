using System;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.AI;
using CheckBook.Application.AI.DTOs;
using CheckBook.Domain.AI;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace CheckBook.Infrastructure.AI
{
    public class CompanyAiSettingsService : ICompanyAiSettingsService
    {
        public const string DataProtectionPurpose = "CheckBook.CompanyAiSetting.ApiKey.v1";

        private readonly ApplicationDbContext _context;
        private readonly IDataProtector _protector;
        private readonly ILogger<CompanyAiSettingsService> _logger;
        private readonly IConfiguration? _configuration;

        public CompanyAiSettingsService(
            ApplicationDbContext context,
            IDataProtectionProvider dataProtectionProvider,
            ILogger<CompanyAiSettingsService> logger,
            IConfiguration? configuration = null)
        {
            _context = context;
            _protector = dataProtectionProvider.CreateProtector(DataProtectionPurpose);
            _logger = logger;
            _configuration = configuration;
        }

        public async Task<CompanyAiSettingsDto> GetSettingsAsync(int companyId, CancellationToken ct = default)
        {
            var entity = await _context.CompanyAiSettings
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);

            if (entity == null)
            {
                return new CompanyAiSettingsDto
                {
                    PrimaryProvider = AiProviderType.Deterministic,
                    AllowExternalProvider = false,
                    HasApiKey = false,
                    ApiKeyMask = null
                };
            }

            return MapToDto(entity);
        }

        public async Task<CompanyAiSettingsDto> UpdateSettingsAsync(
            int companyId,
            UpdateCompanyAiSettingsDto dto,
            string username,
            CancellationToken ct = default)
        {
            if (dto.PrimaryProvider == AiProviderType.Ollama && !string.IsNullOrWhiteSpace(dto.CustomEndpointUrl))
            {
                bool allowTenantOllama = _configuration?.GetValue<bool>("Ai:AllowTenantOllamaEndpoint") ?? false;
                if (!allowTenantOllama)
                {
                    throw new ValidationException("Tenant-supplied CustomEndpointUrl for Ollama is disabled by server policy. Only the server-configured Ollama endpoint may be used.");
                }
            }

            var normalizedEndpoint = await AiEndpointValidator.ValidateAndNormalizeAsync(dto.PrimaryProvider, dto.CustomEndpointUrl, ct);

            var entity = await _context.CompanyAiSettings
                .FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);

            if (entity == null)
            {
                entity = new CompanyAiSetting
                {
                    CompanyId = companyId
                };
                _context.CompanyAiSettings.Add(entity);
            }

            entity.PrimaryProvider = dto.PrimaryProvider;
            entity.AllowExternalProvider = dto.AllowExternalProvider;
            entity.ModelName = string.IsNullOrWhiteSpace(dto.ModelName) ? null : dto.ModelName.Trim();
            entity.CustomEndpointUrl = normalizedEndpoint;
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdatedBy = username;

            if (dto.ClearApiKey)
            {
                entity.EncryptedApiKey = null;
            }
            else if (!string.IsNullOrWhiteSpace(dto.ApiKey))
            {
                entity.EncryptedApiKey = _protector.Protect(dto.ApiKey.Trim());
            }

            await _context.SaveChangesAsync(ct);
            return MapToDto(entity);
        }

        private CompanyAiSettingsDto MapToDto(CompanyAiSetting entity)
        {
            string? mask = null;
            bool hasKey = false;

            if (!string.IsNullOrWhiteSpace(entity.EncryptedApiKey))
            {
                try
                {
                    var plaintext = _protector.Unprotect(entity.EncryptedApiKey);
                    if (!string.IsNullOrEmpty(plaintext))
                    {
                        hasKey = true;
                        mask = MaskApiKey(plaintext);
                    }
                }
                catch (CryptographicException ex)
                {
                    _logger.LogWarning(ex, "Failed to unprotect API key for CompanyId {CompanyId}.", entity.CompanyId);
                }
            }

            return new CompanyAiSettingsDto
            {
                PrimaryProvider = entity.PrimaryProvider,
                AllowExternalProvider = entity.AllowExternalProvider,
                HasApiKey = hasKey,
                ApiKeyMask = mask,
                ModelName = entity.ModelName,
                CustomEndpointUrl = entity.CustomEndpointUrl,
                UpdatedAt = entity.UpdatedAt,
                UpdatedBy = entity.UpdatedBy
            };
        }

        public static string MaskApiKey(string plaintextKey)
        {
            if (string.IsNullOrEmpty(plaintextKey))
                return string.Empty;

            if (plaintextKey.Length <= 4)
                return "••••";

            if (plaintextKey.Length <= 8)
                return $"••••{plaintextKey[^4..]}";

            return $"{plaintextKey[..3]}••••{plaintextKey[^4..]}";
        }
    }
}
