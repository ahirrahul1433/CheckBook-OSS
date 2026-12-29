using CheckBook.Application.Administration.DTOs;
using CheckBook.Application.Administration.Interfaces;
using CheckBook.Domain.Common.Exceptions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Administration.Services
{
    public sealed class GoogleDriveBackupClient : IGoogleDriveBackupClient
    {
        public const string DriveFileScope = "https://www.googleapis.com/auth/drive.file";
        public const string DefaultFolderName = "CheckBook_ERP_Backups";

        private const string OAuthAuthorizeEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
        private const string OAuthTokenEndpoint = "https://oauth2.googleapis.com/token";
        private const string DriveFilesEndpoint = "https://www.googleapis.com/drive/v3/files";
        private const string DriveUploadEndpoint = "https://www.googleapis.com/upload/drive/v3/files";
        private const string DriveAboutEndpoint = "https://www.googleapis.com/drive/v3/about?fields=user(emailAddress),storageQuota(limit,usage,usageInDrive)";

        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;
        private readonly ILogger<GoogleDriveBackupClient> _logger;

        public GoogleDriveBackupClient(
            HttpClient httpClient,
            IConfiguration configuration,
            ILogger<GoogleDriveBackupClient> logger)
        {
            _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public string BuildAuthorizationUrl(string signedState)
        {
            if (string.IsNullOrWhiteSpace(signedState))
            {
                throw new ArgumentException("OAuth state parameter is required.", nameof(signedState));
            }

            var (clientId, _, redirectUri) = ResolveOAuthCredentials(requireClientSecret: false, requireRedirectUri: true);

            var query = new StringBuilder();
            query.Append("client_id=").Append(Uri.EscapeDataString(clientId));
            query.Append("&redirect_uri=").Append(Uri.EscapeDataString(redirectUri!));
            query.Append("&response_type=code");
            query.Append("&scope=").Append(Uri.EscapeDataString(DriveFileScope));
            query.Append("&access_type=offline");
            query.Append("&prompt=consent");
            query.Append("&include_granted_scopes=true");
            query.Append("&state=").Append(Uri.EscapeDataString(signedState));

            return $"{OAuthAuthorizeEndpoint}?{query}";
        }

        public async Task<GoogleOAuthTokenResult> ExchangeCodeForTokensAsync(string code, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                throw new BusinessException("Authorization code is required.", "GOOGLE_OAUTH_CODE_MISSING", 400);
            }

            var (clientId, clientSecret, redirectUri) = ResolveOAuthCredentials(requireClientSecret: true, requireRedirectUri: true);

            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["code"] = code.Trim(),
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret!,
                ["redirect_uri"] = redirectUri!,
                ["grant_type"] = "authorization_code"
            });

            using var response = await _httpClient.PostAsync(OAuthTokenEndpoint, content, cancellationToken);
            string body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                string detail = ExtractGoogleError(body);
                _logger.LogWarning("Google OAuth token exchange failed with status {StatusCode}: {Detail}", (int)response.StatusCode, detail);
                throw new BusinessException(
                    $"Google OAuth token exchange failed ({(int)response.StatusCode}): {detail}",
                    "GOOGLE_OAUTH_EXCHANGE_FAILED",
                    400);
            }

            return ParseTokenResponse(body);
        }

        public async Task<GoogleOAuthTokenResult> RefreshAccessTokenAsync(string refreshToken, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(refreshToken))
            {
                throw new BusinessException("Google Drive refresh token is missing.", "GOOGLE_DRIVE_TOKEN_MISSING", 400);
            }

            var (clientId, clientSecret, _) = ResolveOAuthCredentials(requireClientSecret: true, requireRedirectUri: false);

            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["refresh_token"] = refreshToken.Trim(),
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret!,
                ["grant_type"] = "refresh_token"
            });

            using var response = await _httpClient.PostAsync(OAuthTokenEndpoint, content, cancellationToken);
            string body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                string detail = ExtractGoogleError(body);
                bool revoked = body.Contains("invalid_grant", StringComparison.OrdinalIgnoreCase);
                _logger.LogWarning("Google OAuth refresh failed with status {StatusCode}: {Detail}", (int)response.StatusCode, detail);
                throw new BusinessException(
                    revoked
                        ? "Google Drive authorization was revoked or expired. Please reconnect Google Drive."
                        : $"Failed to refresh Google Drive access token ({(int)response.StatusCode}): {detail}",
                    revoked ? "GOOGLE_DRIVE_AUTH_REVOKED" : "GOOGLE_DRIVE_TOKEN_REFRESH_FAILED",
                    revoked ? 401 : 502);
            }

            return ParseTokenResponse(body);
        }

        public async Task<string> EnsureBackupFolderAsync(
            string accessToken,
            string folderName = DefaultFolderName,
            CancellationToken cancellationToken = default)
        {
            ValidateAccessToken(accessToken);
            string targetName = string.IsNullOrWhiteSpace(folderName) ? DefaultFolderName : folderName.Trim();
            string escapedName = targetName.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);

            string query = $"name = '{escapedName}' and mimeType = 'application/vnd.google-apps.folder' and trashed = false";
            string searchUrl = $"{DriveFilesEndpoint}?q={Uri.EscapeDataString(query)}&fields={Uri.EscapeDataString("files(id,name)")}&spaces=drive&pageSize=1";

            using (var searchRequest = CreateAuthorizedRequest(HttpMethod.Get, searchUrl, accessToken))
            using (var searchResponse = await _httpClient.SendAsync(searchRequest, cancellationToken))
            {
                string searchBody = await searchResponse.Content.ReadAsStringAsync(cancellationToken);
                if (!searchResponse.IsSuccessStatusCode)
                {
                    ThrowDriveHttpError("search backup folder", searchResponse.StatusCode, searchBody);
                }

                using var doc = JsonDocument.Parse(searchBody);
                if (doc.RootElement.TryGetProperty("files", out var filesEl) &&
                    filesEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in filesEl.EnumerateArray())
                    {
                        if (item.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                        {
                            var existingId = idEl.GetString();
                            if (!string.IsNullOrWhiteSpace(existingId))
                            {
                                return existingId;
                            }
                        }
                    }
                }
            }

            string createUrl = $"{DriveFilesEndpoint}?fields={Uri.EscapeDataString("id,name")}";
            string payloadJson = JsonSerializer.Serialize(new
            {
                name = targetName,
                mimeType = "application/vnd.google-apps.folder"
            });

            using var createRequest = CreateAuthorizedRequest(HttpMethod.Post, createUrl, accessToken);
            createRequest.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");

            using var createResponse = await _httpClient.SendAsync(createRequest, cancellationToken);
            string createBody = await createResponse.Content.ReadAsStringAsync(cancellationToken);
            if (!createResponse.IsSuccessStatusCode)
            {
                ThrowDriveHttpError("create backup folder", createResponse.StatusCode, createBody);
            }

            using var createdDoc = JsonDocument.Parse(createBody);
            string? folderId = createdDoc.RootElement.TryGetProperty("id", out var createdIdEl)
                ? createdIdEl.GetString()
                : null;

            if (string.IsNullOrWhiteSpace(folderId))
            {
                throw new BusinessException("Google Drive did not return a folder ID.", "GOOGLE_DRIVE_INVALID_RESPONSE", 502);
            }

            return folderId;
        }

        public async Task<DriveUploadResultDto> UploadEncryptedFileAsync(
            string accessToken,
            string folderId,
            string fileName,
            byte[] encryptedBytes,
            CancellationToken cancellationToken = default,
            IReadOnlyDictionary<string, string>? appProperties = null)
        {
            ValidateAccessToken(accessToken);
            if (string.IsNullOrWhiteSpace(folderId))
            {
                throw new ArgumentException("Google Drive folder ID is required.", nameof(folderId));
            }
            if (string.IsNullOrWhiteSpace(fileName))
            {
                throw new ArgumentException("Backup file name is required.", nameof(fileName));
            }
            ArgumentNullException.ThrowIfNull(encryptedBytes);

            Dictionary<string, string>? sanitizedProps = null;
            if (appProperties != null && appProperties.Count > 0)
            {
                sanitizedProps = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var kv in appProperties)
                {
                    if (sanitizedProps.Count >= 30) break;
                    if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value)) continue;
                    string key = kv.Key.Trim();
                    string val = kv.Value.Trim();
                    if (Encoding.UTF8.GetByteCount(key) + Encoding.UTF8.GetByteCount(val) <= 124)
                    {
                        sanitizedProps[key] = val;
                    }
                }
            }

            string uploadUrl = $"{DriveUploadEndpoint}?uploadType=multipart&fields={Uri.EscapeDataString("id,name,size")}";
            var metadataDict = new Dictionary<string, object>
            {
                ["name"] = fileName.Trim(),
                ["parents"] = new[] { folderId.Trim() }
            };
            if (sanitizedProps != null && sanitizedProps.Count > 0)
            {
                metadataDict["appProperties"] = sanitizedProps;
            }
            string metadataJson = JsonSerializer.Serialize(metadataDict);

            using var multipart = new MultipartContent("related");
            var metadataContent = new StringContent(metadataJson, Encoding.UTF8, "application/json");
            var binaryContent = new ByteArrayContent(encryptedBytes);
            binaryContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            multipart.Add(metadataContent);
            multipart.Add(binaryContent);

            using var request = CreateAuthorizedRequest(HttpMethod.Post, uploadUrl, accessToken);
            request.Content = multipart;

            using var response = await _httpClient.SendAsync(request, cancellationToken);
            string body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                ThrowDriveHttpError("upload encrypted backup", response.StatusCode, body);
            }

            using var doc = JsonDocument.Parse(body);
            string? fileId = doc.RootElement.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
            string? returnedName = doc.RootElement.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : fileName;
            long? sizeBytes = TryGetInt64(doc.RootElement, "size");

            if (string.IsNullOrWhiteSpace(fileId))
            {
                throw new BusinessException("Google Drive upload succeeded without returning a file ID.", "GOOGLE_DRIVE_INVALID_RESPONSE", 502);
            }

            return new DriveUploadResultDto
            {
                FileId = fileId,
                Name = returnedName ?? fileName,
                SizeBytes = sizeBytes ?? encryptedBytes.LongLength
            };
        }

        public async Task<List<DriveFileInfoDto>> ListBackupFilesAsync(
            string accessToken,
            string folderId,
            int pageSize = 100,
            CancellationToken cancellationToken = default)
        {
            ValidateAccessToken(accessToken);
            if (string.IsNullOrWhiteSpace(folderId))
            {
                throw new ArgumentException("Google Drive folder ID is required.", nameof(folderId));
            }

            int cappedSize = Math.Clamp(pageSize, 1, 100);
            string escapedFolderId = folderId.Trim()
                .Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("'", "\\'", StringComparison.Ordinal);

            string query = $"'{escapedFolderId}' in parents and trashed = false";
            string fields = "nextPageToken,files(id,name,size,createdTime,modifiedTime,appProperties)";
            var results = new List<DriveFileInfoDto>();
            string? nextPageToken = null;
            int safetyPageGuard = 0;

            do
            {
                safetyPageGuard++;
                var urlBuilder = new StringBuilder();
                urlBuilder.Append(DriveFilesEndpoint)
                    .Append("?q=").Append(Uri.EscapeDataString(query))
                    .Append("&orderBy=").Append(Uri.EscapeDataString("createdTime desc"))
                    .Append("&fields=").Append(Uri.EscapeDataString(fields))
                    .Append("&spaces=drive&pageSize=").Append(cappedSize);

                if (!string.IsNullOrWhiteSpace(nextPageToken))
                {
                    urlBuilder.Append("&pageToken=").Append(Uri.EscapeDataString(nextPageToken));
                }

                using var request = CreateAuthorizedRequest(HttpMethod.Get, urlBuilder.ToString(), accessToken);
                using var response = await _httpClient.SendAsync(request, cancellationToken);
                string body = await response.Content.ReadAsStringAsync(cancellationToken);

                if (!response.IsSuccessStatusCode)
                {
                    ThrowDriveHttpError("list backup files", response.StatusCode, body);
                }

                using var doc = JsonDocument.Parse(body);
                nextPageToken = doc.RootElement.TryGetProperty("nextPageToken", out var tokenEl) &&
                                tokenEl.ValueKind == JsonValueKind.String
                    ? tokenEl.GetString()
                    : null;

                if (doc.RootElement.TryGetProperty("files", out var filesEl) && filesEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in filesEl.EnumerateArray())
                    {
                        string? fileId = item.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                        string? name = item.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;
                        long sizeBytes = TryGetInt64(item, "size") ?? 0;

                        if (string.IsNullOrWhiteSpace(fileId) || string.IsNullOrWhiteSpace(name))
                        {
                            continue;
                        }

                        if (!name.EndsWith(".cbk.enc", StringComparison.OrdinalIgnoreCase) || sizeBytes <= 0)
                        {
                            continue;
                        }

                        var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        if (item.TryGetProperty("appProperties", out var propsEl) && propsEl.ValueKind == JsonValueKind.Object)
                        {
                            foreach (var prop in propsEl.EnumerateObject())
                            {
                                if (prop.Value.ValueKind == JsonValueKind.String)
                                {
                                    string? val = prop.Value.GetString();
                                    if (!string.IsNullOrWhiteSpace(val))
                                    {
                                        props[prop.Name] = val;
                                    }
                                }
                            }
                        }

                        results.Add(new DriveFileInfoDto
                        {
                            FileId = fileId,
                            Name = name,
                            SizeBytes = sizeBytes,
                            CreatedTimeUtc = TryGetUtcDateTime(item, "createdTime"),
                            ModifiedTimeUtc = TryGetUtcDateTime(item, "modifiedTime"),
                            AppProperties = props
                        });
                    }
                }
            }
            while (!string.IsNullOrWhiteSpace(nextPageToken) && safetyPageGuard < 50);

            results.Sort((a, b) =>
            {
                DateTime ta = ResolveEffectiveTimestampUtc(a);
                DateTime tb = ResolveEffectiveTimestampUtc(b);
                return tb.CompareTo(ta);
            });

            return results;
        }

        private static DateTime ResolveEffectiveTimestampUtc(DriveFileInfoDto file)
        {
            if (file.AppProperties.TryGetValue("backupCreatedAtUtc", out var raw) &&
                DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            {
                return parsed.UtcDateTime;
            }
            return file.CreatedTimeUtc ?? file.ModifiedTimeUtc ?? DateTime.MinValue;
        }

        public async Task<byte[]> DownloadFileAsync(string accessToken, string driveFileId, CancellationToken cancellationToken = default)
        {
            ValidateAccessToken(accessToken);
            if (string.IsNullOrWhiteSpace(driveFileId))
            {
                throw new ArgumentException("Google Drive file ID is required.", nameof(driveFileId));
            }

            string url = $"{DriveFilesEndpoint}/{Uri.EscapeDataString(driveFileId.Trim())}?alt=media";
            using var request = CreateAuthorizedRequest(HttpMethod.Get, url, accessToken);
            using var response = await _httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                string errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    throw new BusinessException("The requested backup file was not found in Google Drive.", "GOOGLE_DRIVE_FILE_NOT_FOUND", 404);
                }
                ThrowDriveHttpError("download backup file", response.StatusCode, errorBody);
            }

            return await response.Content.ReadAsByteArrayAsync(cancellationToken);
        }

        public async Task DeleteFileAsync(string accessToken, string driveFileId, CancellationToken cancellationToken = default)
        {
            ValidateAccessToken(accessToken);
            if (string.IsNullOrWhiteSpace(driveFileId))
            {
                throw new ArgumentException("Google Drive file ID is required.", nameof(driveFileId));
            }

            string url = $"{DriveFilesEndpoint}/{Uri.EscapeDataString(driveFileId.Trim())}";
            using var request = CreateAuthorizedRequest(HttpMethod.Delete, url, accessToken);
            using var response = await _httpClient.SendAsync(request, cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return;
            }

            if (!response.IsSuccessStatusCode)
            {
                string errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                ThrowDriveHttpError("delete pruned backup file", response.StatusCode, errorBody);
            }
        }

        public async Task<DriveAboutInfoDto> GetStorageQuotaAsync(string accessToken, CancellationToken cancellationToken = default)
        {
            ValidateAccessToken(accessToken);

            using var request = CreateAuthorizedRequest(HttpMethod.Get, DriveAboutEndpoint, accessToken);
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            string body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                ThrowDriveHttpError("query Drive storage quota", response.StatusCode, body);
            }

            using var doc = JsonDocument.Parse(body);
            string? email = null;
            if (doc.RootElement.TryGetProperty("user", out var userEl) && userEl.ValueKind == JsonValueKind.Object)
            {
                if (userEl.TryGetProperty("emailAddress", out var emailEl) && emailEl.ValueKind == JsonValueKind.String)
                {
                    email = emailEl.GetString();
                }
            }

            var quota = new DriveStorageQuotaDto();
            if (doc.RootElement.TryGetProperty("storageQuota", out var quotaEl) && quotaEl.ValueKind == JsonValueKind.Object)
            {
                quota.LimitBytes = TryGetInt64(quotaEl, "limit");
                quota.UsageBytes = TryGetInt64(quotaEl, "usage");
                quota.UsageInDriveBytes = TryGetInt64(quotaEl, "usageInDrive");
            }

            return new DriveAboutInfoDto
            {
                EmailAddress = email,
                StorageQuota = quota
            };
        }

        private const string DefaultLocalOAuthRedirectUri =
            "http://localhost:5062/api/backup/cloud/oauth/callback";

        private static string GetDefaultOAuthSecretsFilePath()
        {
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (string.IsNullOrWhiteSpace(programData))
            {
                programData = @"C:\ProgramData";
            }
            return Path.Combine(programData, "CheckBook", "secrets", "google_drive_oauth.json");
        }

        private (string? ClientId, string? ClientSecret, string? RedirectUri) TryLoadOAuthCredentialsFromFile()
        {
            string? configuredPath = ResolveConfig("GoogleDrive:OAuthFilePath", "GOOGLE_DRIVE_OAUTH_FILE");
            string filePath = string.IsNullOrWhiteSpace(configuredPath)
                ? GetDefaultOAuthSecretsFilePath()
                : configuredPath.Trim();

            if (!File.Exists(filePath))
            {
                return (null, null, null);
            }

            try
            {
                string json = File.ReadAllText(filePath);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return (null, null, null);
                }

                JsonElement source = root;
                if (root.TryGetProperty("web", out var webNode) && webNode.ValueKind == JsonValueKind.Object)
                {
                    source = webNode;
                }
                else if (root.TryGetProperty("installed", out var installedNode) && installedNode.ValueKind == JsonValueKind.Object)
                {
                    source = installedNode;
                }

                string? fileClientId = TryReadJsonString(source, "clientId", "ClientId", "client_id");
                string? fileClientSecret = TryReadJsonString(source, "clientSecret", "ClientSecret", "client_secret");
                string? fileRedirectUri = TryReadJsonString(source, "redirectUri", "RedirectUri", "redirect_uri");

                if (string.IsNullOrWhiteSpace(fileRedirectUri)
                    && source.TryGetProperty("redirect_uris", out var urisNode)
                    && urisNode.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in urisNode.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                        {
                            fileRedirectUri = item.GetString();
                            break;
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(fileRedirectUri) && !string.IsNullOrWhiteSpace(fileClientId))
                {
                    fileRedirectUri = DefaultLocalOAuthRedirectUri;
                }

                return (fileClientId, fileClientSecret, fileRedirectUri);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read Google Drive OAuth secrets file at {Path}.", filePath);
                return (null, null, null);
            }
        }

        private static string? TryReadJsonString(JsonElement obj, params string[] keys)
        {
            foreach (var key in keys)
            {
                if (obj.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.String)
                {
                    string? val = prop.GetString();
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        return val;
                    }
                }
            }
            return null;
        }

        private (string ClientId, string? ClientSecret, string? RedirectUri) ResolveOAuthCredentials(
            bool requireClientSecret,
            bool requireRedirectUri)
        {
            string? clientId = ResolveConfig("GoogleDrive:ClientId", "GOOGLE_DRIVE_CLIENT_ID");
            string? clientSecret = ResolveConfig("GoogleDrive:ClientSecret", "GOOGLE_DRIVE_CLIENT_SECRET");
            string? redirectUri = ResolveConfig("GoogleDrive:RedirectUri", "GOOGLE_DRIVE_REDIRECT_URI");

            if (string.IsNullOrWhiteSpace(clientId)
                || (requireClientSecret && string.IsNullOrWhiteSpace(clientSecret))
                || (requireRedirectUri && string.IsNullOrWhiteSpace(redirectUri)))
            {
                var fromFile = TryLoadOAuthCredentialsFromFile();
                clientId = string.IsNullOrWhiteSpace(clientId) ? fromFile.ClientId : clientId;
                clientSecret = string.IsNullOrWhiteSpace(clientSecret) ? fromFile.ClientSecret : clientSecret;
                redirectUri = string.IsNullOrWhiteSpace(redirectUri) ? fromFile.RedirectUri : redirectUri;
            }

            if (string.IsNullOrWhiteSpace(clientId))
            {
                throw new BusinessException(
                    "Google Drive OAuth ClientId is not configured. Set GoogleDrive:ClientId or GOOGLE_DRIVE_CLIENT_ID.",
                    "GOOGLE_DRIVE_NOT_CONFIGURED",
                    400);
            }

            if (requireClientSecret && string.IsNullOrWhiteSpace(clientSecret))
            {
                throw new BusinessException(
                    "Google Drive OAuth ClientSecret is not configured. Set GoogleDrive:ClientSecret or GOOGLE_DRIVE_CLIENT_SECRET.",
                    "GOOGLE_DRIVE_NOT_CONFIGURED",
                    400);
            }

            if (requireRedirectUri && string.IsNullOrWhiteSpace(redirectUri))
            {
                throw new BusinessException(
                    "Google Drive OAuth RedirectUri is not configured. Set GoogleDrive:RedirectUri or GOOGLE_DRIVE_REDIRECT_URI.",
                    "GOOGLE_DRIVE_NOT_CONFIGURED",
                    400);
            }

            return (clientId.Trim(), clientSecret?.Trim(), redirectUri?.Trim());
        }

        private string? ResolveConfig(string sectionKey, string envKey)
        {
            return _configuration[sectionKey]
                ?? _configuration[envKey]
                ?? Environment.GetEnvironmentVariable(envKey);
        }

        private static void ValidateAccessToken(string accessToken)
        {
            if (string.IsNullOrWhiteSpace(accessToken))
            {
                throw new BusinessException("Google Drive access token is missing.", "GOOGLE_DRIVE_TOKEN_MISSING", 401);
            }
        }

        private static HttpRequestMessage CreateAuthorizedRequest(HttpMethod method, string url, string accessToken)
        {
            var request = new HttpRequestMessage(method, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());
            return request;
        }

        private static GoogleOAuthTokenResult ParseTokenResponse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string? accessToken = root.TryGetProperty("access_token", out var atEl) ? atEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(accessToken))
            {
                throw new BusinessException("Google OAuth response did not contain an access_token.", "GOOGLE_DRIVE_INVALID_RESPONSE", 502);
            }

            string? refreshToken = root.TryGetProperty("refresh_token", out var rtEl) ? rtEl.GetString() : null;
            int expiresIn = root.TryGetProperty("expires_in", out var expEl) && expEl.TryGetInt32(out var expVal) ? expVal : 3600;
            string tokenType = root.TryGetProperty("token_type", out var ttEl) ? (ttEl.GetString() ?? "Bearer") : "Bearer";

            return new GoogleOAuthTokenResult
            {
                AccessToken = accessToken,
                RefreshToken = string.IsNullOrWhiteSpace(refreshToken) ? null : refreshToken,
                ExpiresInSeconds = expiresIn,
                TokenType = tokenType
            };
        }

        private void ThrowDriveHttpError(string operation, HttpStatusCode statusCode, string responseBody)
        {
            string detail = ExtractGoogleError(responseBody);
            _logger.LogWarning("Google Drive API failed to {Operation} with status {StatusCode}: {Detail}",
                operation, (int)statusCode, detail);
            int mappedStatus = statusCode switch
            {
                HttpStatusCode.Unauthorized => 401,
                HttpStatusCode.NotFound => 404,
                _ => 502
            };
            throw new BusinessException(
                $"Google Drive failed to {operation} ({(int)statusCode}): {detail}",
                "GOOGLE_DRIVE_API_ERROR",
                mappedStatus);
        }

        private static string ExtractGoogleError(string responseBody)
        {
            if (string.IsNullOrWhiteSpace(responseBody))
            {
                return "Empty error response from Google API.";
            }

            try
            {
                using var doc = JsonDocument.Parse(responseBody);
                var root = doc.RootElement;
                if (root.TryGetProperty("error_description", out var descEl) && descEl.ValueKind == JsonValueKind.String)
                {
                    return Truncate(descEl.GetString() ?? "OAuth error", 300);
                }

                if (root.TryGetProperty("error", out var errEl))
                {
                    if (errEl.ValueKind == JsonValueKind.String)
                    {
                        return Truncate(errEl.GetString() ?? "OAuth error", 300);
                    }
                    if (errEl.ValueKind == JsonValueKind.Object &&
                        errEl.TryGetProperty("message", out var msgEl) &&
                        msgEl.ValueKind == JsonValueKind.String)
                    {
                        return Truncate(msgEl.GetString() ?? "Drive API error", 300);
                    }
                }
            }
            catch (JsonException)
            {
                // Fall back to sanitized text snippet
            }

            return Truncate(responseBody.Replace('\r', ' ').Replace('\n', ' ').Trim(), 300);
        }

        private static long? TryGetInt64(JsonElement obj, string propertyName)
        {
            if (!obj.TryGetProperty(propertyName, out var el))
            {
                return null;
            }

            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var num))
            {
                return num;
            }

            if (el.ValueKind == JsonValueKind.String &&
                long.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }

            return null;
        }

        private static DateTime? TryGetUtcDateTime(JsonElement obj, string propertyName)
        {
            if (!obj.TryGetProperty(propertyName, out var el) || el.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            string? raw = el.GetString();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dto))
            {
                return dto.UtcDateTime;
            }

            return null;
        }

        private static string Truncate(string value, int maxLength)
        {
            return value.Length <= maxLength ? value : value[..maxLength];
        }
    }
}
