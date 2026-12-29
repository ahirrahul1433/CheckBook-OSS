using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.AI;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.AI;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CheckBook.Infrastructure.AI
{
    public class HybridAiModelProvider : IAiModelProvider
    {
        private static readonly JsonSerializerOptions JsonPayloadOptions = new()
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IConfiguration _configuration;
        private readonly ILogger<HybridAiModelProvider> _logger;
        private readonly IDataProtector? _protector;
        private readonly IExecutionContext? _executionContext;
        private readonly IServiceScopeFactory? _scopeFactory;

        public HybridAiModelProvider(
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration,
            ILogger<HybridAiModelProvider> logger,
            IDataProtectionProvider? dataProtectionProvider = null,
            IExecutionContext? executionContext = null,
            IServiceScopeFactory? scopeFactory = null)
        {
            _httpClientFactory = httpClientFactory;
            _configuration = configuration;
            _logger = logger;
            _protector = dataProtectionProvider?.CreateProtector(CompanyAiSettingsService.DataProtectionPurpose);
            _executionContext = executionContext;
            _scopeFactory = scopeFactory;
        }

        private sealed class EffectiveAiConfig
        {
            public AiProviderType PrimaryProvider { get; set; } = AiProviderType.Deterministic;
            public bool AllowExternalProvider { get; set; }
            public bool AllowTenantOllamaEndpoint { get; set; }
            public string? ApiKey { get; set; }
            public string? ModelName { get; set; }
            public string? CustomEndpointUrl { get; set; }
            public string OllamaBaseUrl { get; set; } = "http://127.0.0.1:11434";
            public string OllamaModel { get; set; } = "llama3.2:1b";
            public string DefaultGeminiModel { get; set; } = "gemini-3.5-flash-lite";
            public int TimeoutSeconds { get; set; } = 10;
        }

        private AiOptions LoadServerOptions()
        {
            var opts = new AiOptions();
            _configuration.GetSection("Ai").Bind(opts);

            var aiProviderEnv = _configuration["AI_PROVIDER"]
                ?? Environment.GetEnvironmentVariable("AI_PROVIDER");
            if (!string.IsNullOrWhiteSpace(aiProviderEnv))
            {
                opts.PrimaryProvider = aiProviderEnv.Trim().ToLowerInvariant() switch
                {
                    "none" or "deterministic" => "Deterministic",
                    "ollama" => "Ollama",
                    "gemini" => "Gemini",
                    "hybrid" => "Hybrid",
                    _ => aiProviderEnv.Trim()
                };
            }

            var ollamaUrlEnv = _configuration["OLLAMA_BASE_URL"]
                ?? Environment.GetEnvironmentVariable("OLLAMA_BASE_URL");
            if (!string.IsNullOrWhiteSpace(ollamaUrlEnv))
            {
                opts.OllamaBaseUrl = ollamaUrlEnv.Trim();
            }

            if (string.IsNullOrWhiteSpace(opts.GeminiApiKey) ||
                opts.GeminiApiKey.Contains("CHANGE_ME", StringComparison.OrdinalIgnoreCase))
            {
                var envKey = Environment.GetEnvironmentVariable("Ai__GeminiApiKey")
                    ?? Environment.GetEnvironmentVariable("GEMINI_API_KEY");
                opts.GeminiApiKey = string.IsNullOrWhiteSpace(envKey) ||
                    envKey.Contains("CHANGE_ME", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : envKey.Trim();
            }

            if (string.Equals(opts.PrimaryProvider, "Hybrid", StringComparison.OrdinalIgnoreCase))
            {
                opts.PrimaryProvider = opts.AllowExternalProvider && !string.IsNullOrWhiteSpace(opts.GeminiApiKey)
                    ? "Gemini"
                    : "Ollama";
            }

            return opts;
        }

        private async Task<EffectiveAiConfig> LoadEffectiveConfigAsync(CancellationToken ct)
        {
            var serverOpts = LoadServerOptions();
            var parsedProvider = Enum.TryParse<AiProviderType>(serverOpts.PrimaryProvider, ignoreCase: true, out var p)
                ? p
                : AiProviderType.Deterministic;

            var config = new EffectiveAiConfig
            {
                PrimaryProvider = parsedProvider,
                AllowExternalProvider = serverOpts.AllowExternalProvider,
                AllowTenantOllamaEndpoint = serverOpts.AllowTenantOllamaEndpoint,
                ApiKey = serverOpts.GeminiApiKey,
                ModelName = parsedProvider == AiProviderType.Ollama ? serverOpts.OllamaModel : serverOpts.GeminiModel,
                OllamaBaseUrl = serverOpts.OllamaBaseUrl,
                OllamaModel = serverOpts.OllamaModel,
                DefaultGeminiModel = string.IsNullOrWhiteSpace(serverOpts.GeminiModel) ? "gemini-3.5-flash-lite" : serverOpts.GeminiModel,
                TimeoutSeconds = serverOpts.TimeoutSeconds
            };

            if (_executionContext?.TenantId is not int companyId || companyId <= 0 || _scopeFactory == null)
                return config;

            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetService<ApplicationDbContext>();
                if (db == null)
                    return config;

                var setting = await db.CompanyAiSettings
                    .AsNoTracking()
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);

                if (setting == null)
                    return config;

                // Server-level AllowExternalProvider = false is an enforced privacy kill-switch
                // that tenant-level CompanyAiSettings can never override.
                bool serverAllowsExternal = serverOpts.AllowExternalProvider;
                config.PrimaryProvider = setting.PrimaryProvider;
                config.AllowExternalProvider = serverAllowsExternal && setting.AllowExternalProvider;
                config.ModelName = string.IsNullOrWhiteSpace(setting.ModelName) ? null : setting.ModelName.Trim();
                config.CustomEndpointUrl = string.IsNullOrWhiteSpace(setting.CustomEndpointUrl) ? null : setting.CustomEndpointUrl.Trim();
                config.ApiKey = null;

                if (config.AllowExternalProvider && !string.IsNullOrWhiteSpace(setting.EncryptedApiKey) && _protector != null)
                {
                    try
                    {
                        config.ApiKey = _protector.Unprotect(setting.EncryptedApiKey);
                    }
                    catch (CryptographicException ex)
                    {
                        _logger.LogWarning(ex, "Failed to decrypt BYOK API key for CompanyId {CompanyId}.", companyId);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load CompanyAiSetting for CompanyId {CompanyId}; failing closed to Deterministic.", companyId);
                config.PrimaryProvider = AiProviderType.Deterministic;
                config.AllowExternalProvider = false;
                config.ApiKey = null;
                config.ModelName = null;
                config.CustomEndpointUrl = null;
            }

            return config;
        }

        public string ProviderName => $"Hybrid({LoadServerOptions().PrimaryProvider})";

        public Task<string?> GenerateJsonAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
            => GenerateInternalAsync(systemPrompt, userPrompt, expectJson: true, ct);

        public Task<string?> GenerateTextAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
            => GenerateInternalAsync(systemPrompt, userPrompt, expectJson: false, ct);

        public async Task<string?> GenerateMultimodalJsonAsync(
            string systemPrompt,
            string userPrompt,
            byte[] mediaBytes,
            string mimeType,
            CancellationToken ct = default)
        {
            var cfg = await LoadEffectiveConfigAsync(ct);

            if (!cfg.AllowExternalProvider || string.IsNullOrWhiteSpace(cfg.ApiKey))
            {
                throw new BusinessException("External multimodal AI is disabled. Enable AllowExternalProvider and configure an API key to process audio or image files.");
            }

            var isAudio = mimeType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase);

            switch (cfg.PrimaryProvider)
            {
                case AiProviderType.OpenAiCompatible:
                case AiProviderType.Anthropic:
                    if (isAudio)
                        throw new BusinessException("Call audio requires Gemini or an audio-capable provider.");

                    return cfg.PrimaryProvider == AiProviderType.OpenAiCompatible
                        ? await TryOpenAiCompatibleMultimodalAsync(cfg, systemPrompt, userPrompt, mediaBytes, mimeType, ct)
                        : await TryAnthropicMultimodalAsync(cfg, systemPrompt, userPrompt, mediaBytes, mimeType, ct);

                case AiProviderType.Gemini:
                    return await TryGeminiMultimodalAsync(cfg, systemPrompt, userPrompt, mediaBytes, mimeType, ct);

                case AiProviderType.Deterministic:
                case AiProviderType.Ollama:
                default:
                    throw new BusinessException("Multimodal extraction requires an explicitly configured external multimodal provider (Gemini, OpenAiCompatible, or Anthropic).");
            }
        }

        private async Task<string?> GenerateInternalAsync(string systemPrompt, string userPrompt, bool expectJson, CancellationToken ct)
        {
            var cfg = await LoadEffectiveConfigAsync(ct);

            if (cfg.PrimaryProvider == AiProviderType.Deterministic)
                return null;

            if (cfg.PrimaryProvider == AiProviderType.Ollama)
                return await TryOllamaAsync(cfg, systemPrompt, userPrompt, expectJson, ct);

            if (cfg.AllowExternalProvider && !string.IsNullOrWhiteSpace(cfg.ApiKey))
            {
                string? externalResult = cfg.PrimaryProvider switch
                {
                    AiProviderType.Gemini => await TryGeminiAsync(cfg, systemPrompt, userPrompt, expectJson, ct),
                    AiProviderType.OpenAiCompatible => await TryOpenAiCompatibleAsync(cfg, systemPrompt, userPrompt, expectJson, ct),
                    AiProviderType.Anthropic => await TryAnthropicAsync(cfg, systemPrompt, userPrompt, expectJson, ct),
                    _ => null
                };

                if (!string.IsNullOrWhiteSpace(externalResult))
                    return externalResult;
            }

            // Fallback cleanly to Ollama -> null (Deterministic)
            return await TryOllamaAsync(cfg, systemPrompt, userPrompt, expectJson, ct);
        }

        private async Task<string?> TryOllamaAsync(EffectiveAiConfig cfg, string systemPrompt, string userPrompt, bool expectJson, CancellationToken ct)
        {
            bool usingTenantCustomUrl =
                cfg.AllowTenantOllamaEndpoint &&
                cfg.PrimaryProvider == AiProviderType.Ollama &&
                !string.IsNullOrWhiteSpace(cfg.CustomEndpointUrl);

            if (cfg.PrimaryProvider == AiProviderType.Ollama &&
                !string.IsNullOrWhiteSpace(cfg.CustomEndpointUrl) &&
                !cfg.AllowTenantOllamaEndpoint)
            {
                _logger.LogWarning("Ignoring tenant CustomEndpointUrl for Ollama because Ai:AllowTenantOllamaEndpoint is false.");
            }

            var baseUrl = usingTenantCustomUrl ? cfg.CustomEndpointUrl : cfg.OllamaBaseUrl;

            var model = cfg.PrimaryProvider == AiProviderType.Ollama && !string.IsNullOrWhiteSpace(cfg.ModelName)
                ? cfg.ModelName
                : cfg.OllamaModel;

            if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(model))
                return null;

            try
            {
                bool allowServerLoopback = !usingTenantCustomUrl;
                bool allowServerDockerHost = !usingTenantCustomUrl &&
                    Uri.TryCreate(baseUrl, UriKind.Absolute, out var cfgUri) &&
                    string.Equals(cfgUri.DnsSafeHost, "host.docker.internal", StringComparison.OrdinalIgnoreCase);

                var safeBaseUrl = await AiEndpointValidator.ValidateAndNormalizeAsync(
                    AiProviderType.Ollama,
                    baseUrl,
                    ct,
                    allowServerLoopback: allowServerLoopback,
                    allowServerDockerHost: allowServerDockerHost);
                if (string.IsNullOrWhiteSpace(safeBaseUrl))
                    return null;

                bool isLoopback = AiEndpointValidator.IsLoopbackEndpoint(safeBaseUrl);
                bool isServerDockerHost = !usingTenantCustomUrl &&
                    Uri.TryCreate(safeBaseUrl, UriKind.Absolute, out var safeUri) &&
                    string.Equals(safeUri.DnsSafeHost, "host.docker.internal", StringComparison.OrdinalIgnoreCase);

                if (!isLoopback && !isServerDockerHost && !cfg.AllowExternalProvider)
                {
                    _logger.LogWarning("Blocked non-loopback Ollama dispatch because Ai:AllowExternalProvider is false.");
                    return null;
                }

                var client = _httpClientFactory.CreateClient("AiProvider");
                client.Timeout = TimeSpan.FromSeconds(Math.Clamp(cfg.TimeoutSeconds, 2, 60));

                var url = $"{safeBaseUrl}/api/generate";
                var payload = new
                {
                    model,
                    system = systemPrompt,
                    prompt = userPrompt,
                    stream = false,
                    format = expectJson ? "json" : null
                };

                using var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = JsonContent.Create(payload, options: JsonPayloadOptions)
                };
                if (!usingTenantCustomUrl && isLoopback)
                {
                    request.Options.Set(AiEndpointValidator.AllowLoopbackLocalOllamaOptionKey, true);
                }
                if (isServerDockerHost)
                {
                    request.Options.Set(AiEndpointValidator.AllowServerDockerHostOllamaOptionKey, true);
                }

                using var response = await client.SendAsync(request, ct);
                if (IsRedirectOrError(response, "Ollama"))
                {
                    return null;
                }

                using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                if (doc.RootElement.TryGetProperty("response", out var respProp))
                    return respProp.GetString();

                return null;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Ollama provider call failed; falling back cleanly.");
                return null;
            }
        }

        private async Task<string?> TryGeminiAsync(EffectiveAiConfig cfg, string systemPrompt, string userPrompt, bool expectJson, CancellationToken ct)
        {
            var model = string.IsNullOrWhiteSpace(cfg.ModelName) ? cfg.DefaultGeminiModel : cfg.ModelName;
            if (string.IsNullOrWhiteSpace(cfg.ApiKey) || string.IsNullOrWhiteSpace(model))
                return null;

            try
            {
                var baseUrl = await AiEndpointValidator.ValidateAndNormalizeAsync(AiProviderType.Gemini, cfg.CustomEndpointUrl, ct)
                    ?? "https://generativelanguage.googleapis.com";

                var client = _httpClientFactory.CreateClient("AiProvider");
                client.Timeout = TimeSpan.FromSeconds(Math.Clamp(cfg.TimeoutSeconds, 2, 60));

                var url = $"{baseUrl}/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";
                var payload = new
                {
                    systemInstruction = new
                    {
                        parts = new[] { new { text = systemPrompt } }
                    },
                    contents = new[]
                    {
                        new
                        {
                            role = "user",
                            parts = new[] { new { text = userPrompt } }
                        }
                    },
                    generationConfig = expectJson
                        ? new { responseMimeType = "application/json", temperature = 0.1 }
                        : new { responseMimeType = "text/plain", temperature = 0.2 }
                };

                using var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = JsonContent.Create(payload)
                };
                request.Headers.Add("x-goog-api-key", cfg.ApiKey);

                using var response = await client.SendAsync(request, ct);
                if (IsRedirectOrError(response, "Gemini"))
                {
                    return null;
                }

                return await ExtractGeminiTextAsync(response, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Gemini provider call failed; falling back cleanly.");
                return null;
            }
        }

        private async Task<string?> TryGeminiMultimodalAsync(
            EffectiveAiConfig cfg,
            string systemPrompt,
            string userPrompt,
            byte[] mediaBytes,
            string mimeType,
            CancellationToken ct)
        {
            var model = string.IsNullOrWhiteSpace(cfg.ModelName) ? cfg.DefaultGeminiModel : cfg.ModelName;
            if (string.IsNullOrWhiteSpace(cfg.ApiKey) || string.IsNullOrWhiteSpace(model))
                return null;

            try
            {
                var baseUrl = await AiEndpointValidator.ValidateAndNormalizeAsync(AiProviderType.Gemini, cfg.CustomEndpointUrl, ct)
                    ?? "https://generativelanguage.googleapis.com";

                var client = _httpClientFactory.CreateClient("AiProvider");
                client.Timeout = TimeSpan.FromSeconds(45);

                var url = $"{baseUrl}/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";
                var base64Data = Convert.ToBase64String(mediaBytes);
                var payload = new
                {
                    systemInstruction = new
                    {
                        parts = new[] { new { text = systemPrompt } }
                    },
                    contents = new[]
                    {
                        new
                        {
                            role = "user",
                            parts = new object[]
                            {
                                new { text = userPrompt },
                                new
                                {
                                    inlineData = new
                                    {
                                        mimeType,
                                        data = base64Data
                                    }
                                }
                            }
                        }
                    },
                    generationConfig = new
                    {
                        responseMimeType = "application/json",
                        temperature = 0.1
                    }
                };

                using var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = JsonContent.Create(payload)
                };
                request.Headers.Add("x-goog-api-key", cfg.ApiKey);

                using var response = await client.SendAsync(request, ct);
                if (IsRedirectOrError(response, "Gemini multimodal"))
                {
                    return null;
                }

                return await ExtractGeminiTextAsync(response, ct);
            }
            catch (BusinessException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Gemini multimodal provider call failed; returning null.");
                return null;
            }
        }

        internal static async Task<string?> ExtractGeminiTextAsync(HttpResponseMessage response, CancellationToken ct)
        {
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("candidates", out var candidates) &&
                candidates.GetArrayLength() > 0)
            {
                var first = candidates[0];
                if (first.TryGetProperty("content", out var content) &&
                    content.TryGetProperty("parts", out var parts) &&
                    parts.ValueKind == JsonValueKind.Array &&
                    parts.GetArrayLength() > 0)
                {
                    var sb = new System.Text.StringBuilder();
                    string? lastText = null;

                    foreach (var part in parts.EnumerateArray())
                    {
                        bool isThought = part.TryGetProperty("thought", out var thoughtProp) &&
                                         thoughtProp.ValueKind == JsonValueKind.True;

                        if (part.TryGetProperty("text", out var textProp) &&
                            textProp.ValueKind == JsonValueKind.String)
                        {
                            var txt = textProp.GetString();
                            if (!string.IsNullOrEmpty(txt))
                            {
                                lastText = txt;
                                if (!isThought)
                                {
                                    sb.Append(txt);
                                }
                            }
                        }
                    }

                    if (sb.Length > 0)
                        return sb.ToString();

                    return lastText;
                }
            }
            return null;
        }

        private async Task<string?> TryOpenAiCompatibleAsync(EffectiveAiConfig cfg, string systemPrompt, string userPrompt, bool expectJson, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(cfg.ApiKey))
                return null;

            var model = string.IsNullOrWhiteSpace(cfg.ModelName) ? "gpt-4o-mini" : cfg.ModelName;

            try
            {
                var url = await ResolveOpenAiEndpointAsync(cfg.CustomEndpointUrl, ct);
                var client = _httpClientFactory.CreateClient("AiProvider");
                client.Timeout = TimeSpan.FromSeconds(Math.Clamp(cfg.TimeoutSeconds, 2, 60));

                var payload = new
                {
                    model,
                    messages = new[]
                    {
                        new { role = "system", content = systemPrompt },
                        new { role = "user", content = userPrompt }
                    },
                    temperature = expectJson ? 0.1 : 0.2,
                    response_format = expectJson ? new { type = "json_object" } : null
                };

                using var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = JsonContent.Create(payload, options: JsonPayloadOptions)
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);

                using var response = await client.SendAsync(request, ct);
                if (IsRedirectOrError(response, "OpenAiCompatible"))
                {
                    return null;
                }

                return await ExtractOpenAiTextAsync(response, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "OpenAiCompatible provider call failed; falling back cleanly.");
                return null;
            }
        }

        private async Task<string?> TryOpenAiCompatibleMultimodalAsync(
            EffectiveAiConfig cfg,
            string systemPrompt,
            string userPrompt,
            byte[] mediaBytes,
            string mimeType,
            CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(cfg.ApiKey))
                return null;

            var model = string.IsNullOrWhiteSpace(cfg.ModelName) ? "gpt-4o-mini" : cfg.ModelName;

            try
            {
                var url = await ResolveOpenAiEndpointAsync(cfg.CustomEndpointUrl, ct);
                var client = _httpClientFactory.CreateClient("AiProvider");
                client.Timeout = TimeSpan.FromSeconds(45);

                var dataUri = $"data:{mimeType};base64,{Convert.ToBase64String(mediaBytes)}";
                var payload = new
                {
                    model,
                    messages = new object[]
                    {
                        new { role = "system", content = systemPrompt },
                        new
                        {
                            role = "user",
                            content = new object[]
                            {
                                new { type = "text", text = userPrompt },
                                new { type = "image_url", image_url = new { url = dataUri } }
                            }
                        }
                    },
                    temperature = 0.1,
                    response_format = new { type = "json_object" }
                };

                using var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = JsonContent.Create(payload, options: JsonPayloadOptions)
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);

                using var response = await client.SendAsync(request, ct);
                if (IsRedirectOrError(response, "OpenAiCompatible multimodal"))
                {
                    return null;
                }

                return await ExtractOpenAiTextAsync(response, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "OpenAiCompatible multimodal provider call failed; returning null.");
                return null;
            }
        }

        private static async Task<string> ResolveOpenAiEndpointAsync(string? customEndpointUrl, CancellationToken ct)
        {
            var safe = await AiEndpointValidator.ValidateAndNormalizeAsync(AiProviderType.OpenAiCompatible, customEndpointUrl, ct);
            if (string.IsNullOrWhiteSpace(safe))
                return "https://api.openai.com/v1/chat/completions";

            if (safe.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
                return safe;
            if (safe.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
                return $"{safe}/chat/completions";

            return $"{safe}/v1/chat/completions";
        }

        private static async Task<string?> ExtractOpenAiTextAsync(HttpResponseMessage response, CancellationToken ct)
        {
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("choices", out var choices) &&
                choices.GetArrayLength() > 0 &&
                choices[0].TryGetProperty("message", out var msg) &&
                msg.TryGetProperty("content", out var content))
            {
                return content.GetString();
            }
            return null;
        }

        private async Task<string?> TryAnthropicAsync(EffectiveAiConfig cfg, string systemPrompt, string userPrompt, bool expectJson, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(cfg.ApiKey))
                return null;

            var model = string.IsNullOrWhiteSpace(cfg.ModelName) ? "claude-3-5-haiku-latest" : cfg.ModelName;

            try
            {
                var url = await ResolveAnthropicEndpointAsync(cfg.CustomEndpointUrl, ct);
                var client = _httpClientFactory.CreateClient("AiProvider");
                client.Timeout = TimeSpan.FromSeconds(Math.Clamp(cfg.TimeoutSeconds, 2, 60));

                var payload = new
                {
                    model,
                    max_tokens = 2048,
                    system = systemPrompt,
                    messages = new[]
                    {
                        new { role = "user", content = userPrompt }
                    },
                    temperature = expectJson ? 0.1 : 0.2
                };

                using var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = JsonContent.Create(payload, options: JsonPayloadOptions)
                };
                request.Headers.Add("x-api-key", cfg.ApiKey);
                request.Headers.Add("anthropic-version", "2023-06-01");

                using var response = await client.SendAsync(request, ct);
                if (IsRedirectOrError(response, "Anthropic"))
                {
                    return null;
                }

                return await ExtractAnthropicTextAsync(response, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Anthropic provider call failed; falling back cleanly.");
                return null;
            }
        }

        private async Task<string?> TryAnthropicMultimodalAsync(
            EffectiveAiConfig cfg,
            string systemPrompt,
            string userPrompt,
            byte[] mediaBytes,
            string mimeType,
            CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(cfg.ApiKey))
                return null;

            var model = string.IsNullOrWhiteSpace(cfg.ModelName) ? "claude-3-5-haiku-latest" : cfg.ModelName;

            try
            {
                var url = await ResolveAnthropicEndpointAsync(cfg.CustomEndpointUrl, ct);
                var client = _httpClientFactory.CreateClient("AiProvider");
                client.Timeout = TimeSpan.FromSeconds(45);

                var base64Data = Convert.ToBase64String(mediaBytes);
                var payload = new
                {
                    model,
                    max_tokens = 2048,
                    system = systemPrompt,
                    messages = new object[]
                    {
                        new
                        {
                            role = "user",
                            content = new object[]
                            {
                                new
                                {
                                    type = "image",
                                    source = new
                                    {
                                        type = "base64",
                                        media_type = mimeType,
                                        data = base64Data
                                    }
                                },
                                new { type = "text", text = userPrompt }
                            }
                        }
                    },
                    temperature = 0.1
                };

                using var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = JsonContent.Create(payload, options: JsonPayloadOptions)
                };
                request.Headers.Add("x-api-key", cfg.ApiKey);
                request.Headers.Add("anthropic-version", "2023-06-01");

                using var response = await client.SendAsync(request, ct);
                if (IsRedirectOrError(response, "Anthropic multimodal"))
                {
                    return null;
                }

                return await ExtractAnthropicTextAsync(response, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Anthropic multimodal provider call failed; returning null.");
                return null;
            }
        }

        private static async Task<string> ResolveAnthropicEndpointAsync(string? customEndpointUrl, CancellationToken ct)
        {
            var safe = await AiEndpointValidator.ValidateAndNormalizeAsync(AiProviderType.Anthropic, customEndpointUrl, ct);
            if (string.IsNullOrWhiteSpace(safe))
                return "https://api.anthropic.com/v1/messages";

            if (safe.EndsWith("/messages", StringComparison.OrdinalIgnoreCase))
                return safe;
            if (safe.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
                return $"{safe}/messages";

            return $"{safe}/v1/messages";
        }

        private bool IsRedirectOrError(HttpResponseMessage response, string providerName)
        {
            var statusCode = (int)response.StatusCode;
            if (statusCode >= 300 && statusCode <= 399)
            {
                _logger.LogWarning("{ProviderName} provider attempted HTTP redirect ({StatusCode}), which is blocked for SSRF protection.", providerName, response.StatusCode);
                return true;
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("{ProviderName} provider returned HTTP {StatusCode}.", providerName, response.StatusCode);
                return true;
            }

            return false;
        }

        private static async Task<string?> ExtractAnthropicTextAsync(HttpResponseMessage response, CancellationToken ct)
        {
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("content", out var content) &&
                content.GetArrayLength() > 0 &&
                content[0].TryGetProperty("text", out var text))
            {
                return text.GetString();
            }
            return null;
        }
    }
}
