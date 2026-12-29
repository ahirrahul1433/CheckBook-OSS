using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace CheckBook.API.Controllers
{
    public sealed record AppVersionResponse(
        string LatestVersion,
        int BuildNumber,
        string MinSupportedVersion,
        string ReleaseNotes,
        string WindowsDownloadUrl,
        bool DirectDownloadAvailable = false);

    [ApiController]
    [Route("api/app")]
    public partial class AppVersionController(
        IConfiguration configuration,
        IHttpClientFactory? httpClientFactory = null,
        IMemoryCache? memoryCache = null) : ControllerBase
    {
        private const string LatestReleaseMetadataUrl =
            "https://api.github.com/repos/ahirrahul1433/CheckBook-OSS/releases/latest";
        private const string DefaultLatestVersion = "2.1.9";
        private const int DefaultBuildNumber = 219;
        private const string DefaultMinSupportedVersion = "1.6.0";
        private const string DefaultReleaseNotes =
            "Branded Startup Splash, PostgreSQL Startup Retry, Lightweight Virtualized Day Book, Lazy Report Exports & Cross-Type UTR Bulk Import";
        private const string DefaultWindowsDownloadUrl =
            "https://github.com/ahirrahul1433/CheckBook-OSS/releases/latest";
        private const string UpdaterUserAgent = "CheckBook-ERP-Updater/2.1.9";
        private const string LatestReleaseCacheKey = "AppVersionController:LatestGitHubRelease";
        private static readonly TimeSpan ReleaseCacheDuration = TimeSpan.FromMinutes(5);

        private sealed record CachedGitHubRelease(
            string Version,
            int BuildNumber,
            string? ReleaseNotes,
            string? HtmlUrl);

        [GeneratedRegex(@"\bBuild\s*(?:Number)?\s*[:#]?\s*(\d{3,6})\b", RegexOptions.IgnoreCase)]
        private static partial Regex ExplicitBuildNumberRegex();

        private readonly IConfiguration _configuration = configuration;
        private readonly IHttpClientFactory? _httpClientFactory = httpClientFactory;
        private readonly IMemoryCache? _memoryCache = memoryCache;

        [HttpGet("version")]
        [AllowAnonymous]
        public async Task<ActionResult<AppVersionResponse>> GetVersion(CancellationToken cancellationToken = default)
        {
            var latestVersion = _configuration["AppRelease:LatestVersion"];
            if (string.IsNullOrWhiteSpace(latestVersion))
            {
                latestVersion = DefaultLatestVersion;
            }

            var buildNumber = DefaultBuildNumber;
            var rawBuild = _configuration["AppRelease:BuildNumber"];
            if (!string.IsNullOrWhiteSpace(rawBuild) && int.TryParse(rawBuild, out var parsedBuild))
            {
                buildNumber = parsedBuild;
            }

            var minSupportedVersion = _configuration["AppRelease:MinSupportedVersion"];
            if (string.IsNullOrWhiteSpace(minSupportedVersion))
            {
                minSupportedVersion = DefaultMinSupportedVersion;
            }

            var releaseNotes = _configuration["AppRelease:ReleaseNotes"];
            if (string.IsNullOrWhiteSpace(releaseNotes))
            {
                releaseNotes = DefaultReleaseNotes;
            }

            var windowsDownloadUrl = _configuration["AppRelease:WindowsDownloadUrl"];
            if (string.IsNullOrWhiteSpace(windowsDownloadUrl))
            {
                windowsDownloadUrl = DefaultWindowsDownloadUrl;
            }

            var liveRelease = await GetCachedOrFetchLatestReleaseAsync(cancellationToken);
            if (liveRelease is not null &&
                IsHigherRelease(liveRelease.Version, liveRelease.BuildNumber, latestVersion, buildNumber))
            {
                latestVersion = liveRelease.Version;
                buildNumber = liveRelease.BuildNumber;

                if (string.IsNullOrWhiteSpace(_configuration["AppRelease:ReleaseNotes"]) &&
                    !string.IsNullOrWhiteSpace(liveRelease.ReleaseNotes))
                {
                    releaseNotes = liveRelease.ReleaseNotes;
                }

                if (string.IsNullOrWhiteSpace(_configuration["AppRelease:WindowsDownloadUrl"]) &&
                    !string.IsNullOrWhiteSpace(liveRelease.HtmlUrl))
                {
                    windowsDownloadUrl = liveRelease.HtmlUrl;
                }
            }

            var directDownloadAvailable = !string.IsNullOrWhiteSpace(ResolveGitHubReleaseToken());

            return Ok(new AppVersionResponse(
                LatestVersion: latestVersion,
                BuildNumber: buildNumber,
                MinSupportedVersion: minSupportedVersion,
                ReleaseNotes: releaseNotes,
                WindowsDownloadUrl: windowsDownloadUrl,
                DirectDownloadAvailable: directDownloadAvailable));
        }

        [HttpGet("download-installer")]
        [AllowAnonymous]
        public async Task<IActionResult> DownloadInstaller(CancellationToken cancellationToken)
        {
            var token = ResolveGitHubReleaseToken();
            if (string.IsNullOrWhiteSpace(token))
            {
                return Problem(
                    title: "Direct download unavailable",
                    detail: "GitHub release token is not configured on this server.",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            var client = _httpClientFactory?.CreateClient() ?? new HttpClient();
            client.Timeout = TimeSpan.FromMinutes(5);

            using var metaReq = new HttpRequestMessage(HttpMethod.Get, LatestReleaseMetadataUrl);
            metaReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            metaReq.Headers.UserAgent.ParseAdd(UpdaterUserAgent);
            metaReq.Headers.Accept.ParseAdd("application/vnd.github+json");

            using var metaRes = await client.SendAsync(metaReq, cancellationToken);
            if (!metaRes.IsSuccessStatusCode)
            {
                return Problem(
                    title: "Unable to query release metadata",
                    detail: $"GitHub release lookup returned {(int)metaRes.StatusCode}.",
                    statusCode: StatusCodes.Status502BadGateway);
            }

            await using var metaStream = await metaRes.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(metaStream, cancellationToken: cancellationToken);

            if (!doc.RootElement.TryGetProperty("assets", out var assets) ||
                assets.ValueKind != JsonValueKind.Array)
            {
                return Problem(
                    title: "Installer asset not found",
                    detail: "Latest GitHub release does not contain downloadable assets.",
                    statusCode: StatusCodes.Status404NotFound);
            }

            string? setupAssetUrl = null;
            string? setupAssetName = null;
            long? setupAssetSize = null;
            string? shaSumsUrl = null;

            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                var url = asset.TryGetProperty("url", out var u) ? u.GetString() : null;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
                {
                    continue;
                }

                if (name.StartsWith("CheckBook_Setup_v", StringComparison.OrdinalIgnoreCase) &&
                    name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    setupAssetName = name;
                    setupAssetUrl = url;
                    if (asset.TryGetProperty("size", out var s) && s.TryGetInt64(out var parsedSize))
                    {
                        setupAssetSize = parsedSize;
                    }
                }
                else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                {
                    shaSumsUrl = url;
                }
            }

            if (string.IsNullOrWhiteSpace(setupAssetUrl) || string.IsNullOrWhiteSpace(setupAssetName))
            {
                return Problem(
                    title: "Installer asset not found",
                    detail: "No CheckBook_Setup_v*.exe asset was found in the latest release.",
                    statusCode: StatusCodes.Status404NotFound);
            }

            string? expectedSha256 = null;
            if (!string.IsNullOrWhiteSpace(shaSumsUrl))
            {
                try
                {
                    using var shaReq = new HttpRequestMessage(HttpMethod.Get, shaSumsUrl);
                    shaReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    shaReq.Headers.UserAgent.ParseAdd(UpdaterUserAgent);
                    shaReq.Headers.Accept.ParseAdd("application/octet-stream");

                    using var shaRes = await client.SendAsync(shaReq, cancellationToken);
                    if (shaRes.IsSuccessStatusCode)
                    {
                        var shaText = await shaRes.Content.ReadAsStringAsync(cancellationToken);
                        expectedSha256 = ParseSha256ForFile(shaText, setupAssetName);
                    }
                }
                catch
                {
                    // Non-fatal: continue streaming installer even if SHA256SUMS.txt could not be fetched.
                }
            }

            var downloadReq = new HttpRequestMessage(HttpMethod.Get, setupAssetUrl);
            downloadReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            downloadReq.Headers.UserAgent.ParseAdd(UpdaterUserAgent);
            downloadReq.Headers.Accept.ParseAdd("application/octet-stream");

            var downloadRes = await client.SendAsync(
                downloadReq,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            if (!downloadRes.IsSuccessStatusCode)
            {
                downloadRes.Dispose();
                return Problem(
                    title: "Installer download failed",
                    detail: $"GitHub asset download returned {(int)downloadRes.StatusCode}.",
                    statusCode: StatusCodes.Status502BadGateway);
            }

            Response?.RegisterForDispose(downloadRes);
            if (_httpClientFactory is null)
            {
                Response?.RegisterForDispose(client);
            }

            if (!string.IsNullOrWhiteSpace(expectedSha256) && Response is not null)
            {
                Response.Headers["X-File-Sha256"] = expectedSha256;
            }

            var contentLength = downloadRes.Content.Headers.ContentLength ?? setupAssetSize;
            if (contentLength.HasValue && contentLength.Value > 0 && Response is not null)
            {
                Response.ContentLength = contentLength.Value;
            }

            var stream = await downloadRes.Content.ReadAsStreamAsync(cancellationToken);
            return File(stream, "application/octet-stream", setupAssetName);
        }

        private async Task<CachedGitHubRelease?> GetCachedOrFetchLatestReleaseAsync(CancellationToken cancellationToken)
        {
            if (_httpClientFactory is null)
            {
                return null;
            }

            if (_memoryCache is not null &&
                _memoryCache.TryGetValue<CachedGitHubRelease>(LatestReleaseCacheKey, out var cached) &&
                cached is not null)
            {
                return cached;
            }

            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));

                var client = _httpClientFactory.CreateClient();
                using var req = new HttpRequestMessage(HttpMethod.Get, LatestReleaseMetadataUrl);
                var token = ResolveGitHubReleaseToken();
                if (!string.IsNullOrWhiteSpace(token))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                }
                req.Headers.UserAgent.ParseAdd(UpdaterUserAgent);
                req.Headers.Accept.ParseAdd("application/vnd.github+json");

                using var res = await client.SendAsync(req, timeoutCts.Token);
                if (!res.IsSuccessStatusCode)
                {
                    return null;
                }

                await using var stream = await res.Content.ReadAsStreamAsync(timeoutCts.Token);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeoutCts.Token);

                var tagName = doc.RootElement.TryGetProperty("tag_name", out var tagProp)
                    ? tagProp.GetString()
                    : null;
                var releaseName = doc.RootElement.TryGetProperty("name", out var nameProp)
                    ? nameProp.GetString()
                    : null;
                var releaseBody = doc.RootElement.TryGetProperty("body", out var bodyProp)
                    ? bodyProp.GetString()
                    : null;
                var htmlUrl = doc.RootElement.TryGetProperty("html_url", out var htmlProp)
                    ? htmlProp.GetString()
                    : null;

                if (!TryParseReleaseTag(tagName, releaseName, releaseBody, out var version, out var buildNumber))
                {
                    return null;
                }

                var trimmedNotes = string.IsNullOrWhiteSpace(releaseBody)
                    ? null
                    : releaseBody.Trim();
                if (trimmedNotes is { Length: > 500 })
                {
                    trimmedNotes = trimmedNotes[..497].TrimEnd() + "...";
                }

                var parsed = new CachedGitHubRelease(version, buildNumber, trimmedNotes, htmlUrl);
                _memoryCache?.Set(LatestReleaseCacheKey, parsed, ReleaseCacheDuration);
                return parsed;
            }
            catch
            {
                // Fall back gracefully to configuration / default release metadata on any network or parse failure.
                return null;
            }
        }

        internal static bool TryParseReleaseTag(
            string? tagName,
            string? releaseName,
            string? releaseBody,
            out string normalizedVersion,
            out int buildNumber)
        {
            normalizedVersion = string.Empty;
            buildNumber = 0;

            if (string.IsNullOrWhiteSpace(tagName))
            {
                return false;
            }

            var raw = tagName.Trim().TrimStart('v', 'V');
            int? explicitBuild = null;
            var plusIndex = raw.IndexOf('+');
            if (plusIndex >= 0)
            {
                var buildSuffix = raw[(plusIndex + 1)..];
                if (int.TryParse(buildSuffix, out var parsedPlusBuild) && parsedPlusBuild > 0)
                {
                    explicitBuild = parsedPlusBuild;
                }
                raw = raw[..plusIndex];
            }

            var dashIndex = raw.IndexOf('-');
            if (dashIndex >= 0)
            {
                raw = raw[..dashIndex];
            }

            if (!Version.TryParse(raw, out var ver) || ver.Major < 0 || ver.Minor < 0)
            {
                return false;
            }

            var patch = ver.Build >= 0 ? ver.Build : 0;
            normalizedVersion = $"{ver.Major}.{ver.Minor}.{patch}";
            var derivedBuild = (ver.Major * 100) + (ver.Minor * 10) + patch;

            if (!explicitBuild.HasValue)
            {
                foreach (var source in new[] { releaseName, releaseBody })
                {
                    if (string.IsNullOrWhiteSpace(source))
                    {
                        continue;
                    }

                    var match = ExplicitBuildNumberRegex().Match(source);
                    if (match.Success && int.TryParse(match.Groups[1].Value, out var metaBuild) && metaBuild > 0)
                    {
                        explicitBuild = metaBuild;
                        break;
                    }
                }
            }

            buildNumber = explicitBuild.HasValue
                ? Math.Max(derivedBuild, explicitBuild.Value)
                : derivedBuild;
            return buildNumber > 0;
        }

        internal static bool IsHigherRelease(
            string candidateVersion,
            int candidateBuild,
            string fallbackVersion,
            int fallbackBuild)
        {
            if (candidateBuild > fallbackBuild)
            {
                return true;
            }

            if (Version.TryParse(candidateVersion, out var cVer) &&
                Version.TryParse(fallbackVersion, out var fVer) &&
                cVer > fVer)
            {
                return true;
            }

            return false;
        }

        private string? ResolveGitHubReleaseToken()
        {
            var token = _configuration["GitHub:ReleaseToken"];
            if (!string.IsNullOrWhiteSpace(token))
            {
                return token.Trim();
            }

            token = _configuration["GITHUB_RELEASE_TOKEN"];
            if (!string.IsNullOrWhiteSpace(token))
            {
                return token.Trim();
            }

            var envToken = Environment.GetEnvironmentVariable("GITHUB_RELEASE_TOKEN");
            return string.IsNullOrWhiteSpace(envToken) ? null : envToken.Trim();
        }

        internal static string? ParseSha256ForFile(string shaSumsContent, string fileName)
        {
            if (string.IsNullOrWhiteSpace(shaSumsContent) || string.IsNullOrWhiteSpace(fileName))
            {
                return null;
            }

            var lines = shaSumsContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 &&
                    parts[^1].TrimStart('*').Equals(fileName, StringComparison.OrdinalIgnoreCase) &&
                    parts[0].Length == 64)
                {
                    return parts[0].ToLowerInvariant();
                }
            }

            return null;
        }
    }
}
