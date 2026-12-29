using CheckBook.API.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests.Unit.Controllers
{
    public class V16U3AppVersionTests
    {
        private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
            : HttpMessageHandler
        {
            public int CallCount { get; private set; }
            public HttpRequestMessage? LastRequest { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                CallCount++;
                LastRequest = request;
                return Task.FromResult(responder(request));
            }
        }

        private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
        {
            public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
        }

        [Fact]
        public async Task GetVersion_ReturnsDefaults_WhenConfigurationIsEmpty()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>())
                .Build();

            var controller = new AppVersionController(config);

            var result = await controller.GetVersion();
            var okResult = Assert.IsType<OkObjectResult>(result.Result);
            var payload = Assert.IsType<AppVersionResponse>(okResult.Value);

            Assert.Equal("2.1.9", payload.LatestVersion);
            Assert.Equal(219, payload.BuildNumber);
            Assert.Equal("1.6.0", payload.MinSupportedVersion);
            Assert.Equal("Branded Startup Splash, PostgreSQL Startup Retry, Lightweight Virtualized Day Book, Lazy Report Exports & Cross-Type UTR Bulk Import", payload.ReleaseNotes);
            Assert.Equal("https://github.com/ahirrahul1433/CheckBook-OSS/releases/latest", payload.WindowsDownloadUrl);
        }

        [Fact]
        public async Task GetVersion_RespectsConfigurationOverrides()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["AppRelease:LatestVersion"] = "1.7.0",
                    ["AppRelease:BuildNumber"] = "171",
                    ["AppRelease:MinSupportedVersion"] = "1.6.1",
                    ["AppRelease:ReleaseNotes"] = "Major GST & UI release",
                    ["AppRelease:WindowsDownloadUrl"] = "https://example.com/CheckBook-1.7.0-Setup.exe"
                })
                .Build();

            var controller = new AppVersionController(config);

            var result = await controller.GetVersion();
            var okResult = Assert.IsType<OkObjectResult>(result.Result);
            var payload = Assert.IsType<AppVersionResponse>(okResult.Value);

            Assert.Equal("1.7.0", payload.LatestVersion);
            Assert.Equal(171, payload.BuildNumber);
            Assert.Equal("1.6.1", payload.MinSupportedVersion);
            Assert.Equal("Major GST & UI release", payload.ReleaseNotes);
            Assert.Equal("https://example.com/CheckBook-1.7.0-Setup.exe", payload.WindowsDownloadUrl);
        }

        [Fact]
        public async Task GetVersion_FallsBackToDefaultBuildNumber_WhenBuildNumberIsInvalid()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["AppRelease:BuildNumber"] = "not-an-int"
                })
                .Build();

            var controller = new AppVersionController(config);

            var result = await controller.GetVersion();
            var okResult = Assert.IsType<OkObjectResult>(result.Result);
            var payload = Assert.IsType<AppVersionResponse>(okResult.Value);

            Assert.Equal(219, payload.BuildNumber);
        }

        [Fact]
        public void GetVersion_IsMarkedAllowAnonymous()
        {
            var method = typeof(AppVersionController).GetMethod(nameof(AppVersionController.GetVersion));
            Assert.NotNull(method);
            var allowAnonymous = method!.GetCustomAttributes(typeof(AllowAnonymousAttribute), inherit: true);
            Assert.True(allowAnonymous.Any());
        }

        [Fact]
        public void DownloadInstaller_IsMarkedAllowAnonymous_AndNotAuthorize()
        {
            var method = typeof(AppVersionController).GetMethod(nameof(AppVersionController.DownloadInstaller));
            Assert.NotNull(method);
            var allowAnonymous = method!.GetCustomAttributes(typeof(AllowAnonymousAttribute), inherit: true);
            var authorize = method.GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true);
            Assert.True(allowAnonymous.Any());
            Assert.Empty(authorize);
        }

        [Fact]
        public async Task GetVersion_QueriesGitHubLatestRelease_CachesInMemory_AndSurfacesHigherRelease()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["GITHUB_RELEASE_TOKEN"] = "test-release-token"
                })
                .Build();

            var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    {
                      "tag_name": "v2.2.0",
                      "name": "CheckBook ERP v2.2.0",
                      "body": "Auto-surfaced release v2.2.0",
                      "html_url": "https://github.com/ahirrahul1433/CheckBook-OSS/releases/tag/v2.2.0"
                    }
                    """,
                    Encoding.UTF8,
                    "application/json")
            });

            using var cache = new MemoryCache(new MemoryCacheOptions());
            var controller = new AppVersionController(config, new StubHttpClientFactory(handler), cache);

            var first = Assert.IsType<OkObjectResult>((await controller.GetVersion()).Result);
            var firstPayload = Assert.IsType<AppVersionResponse>(first.Value);
            Assert.Equal("2.2.0", firstPayload.LatestVersion);
            Assert.Equal(220, firstPayload.BuildNumber);
            Assert.Equal("Auto-surfaced release v2.2.0", firstPayload.ReleaseNotes);
            Assert.Equal("https://github.com/ahirrahul1433/CheckBook-OSS/releases/tag/v2.2.0", firstPayload.WindowsDownloadUrl);
            Assert.Equal("Bearer", handler.LastRequest?.Headers.Authorization?.Scheme);
            Assert.Equal("test-release-token", handler.LastRequest?.Headers.Authorization?.Parameter);

            // Second call within 5 minutes must hit IMemoryCache without issuing another HTTP request
            var second = Assert.IsType<OkObjectResult>((await controller.GetVersion()).Result);
            var secondPayload = Assert.IsType<AppVersionResponse>(second.Value);
            Assert.Equal("2.2.0", secondPayload.LatestVersion);
            Assert.Equal(220, secondPayload.BuildNumber);
            Assert.Equal(1, handler.CallCount);
        }

        [Fact]
        public async Task GetVersion_FallsBackToDefaults_WhenGitHubFailsOrReturnsOlderRelease()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>())
                .Build();

            var failingHandler = new StubHttpMessageHandler(_ => throw new HttpRequestException("Network unavailable"));
            var controllerOnError = new AppVersionController(config, new StubHttpClientFactory(failingHandler));

            var errorResult = Assert.IsType<OkObjectResult>((await controllerOnError.GetVersion()).Result);
            var errorPayload = Assert.IsType<AppVersionResponse>(errorResult.Value);
            Assert.Equal("2.1.9", errorPayload.LatestVersion);
            Assert.Equal(219, errorPayload.BuildNumber);

            var olderHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"tag_name":"v2.1.0","name":"v2.1.0","body":"Old release"}""",
                    Encoding.UTF8,
                    "application/json")
            });
            var controllerWithOlder = new AppVersionController(config, new StubHttpClientFactory(olderHandler));

            var olderResult = Assert.IsType<OkObjectResult>((await controllerWithOlder.GetVersion()).Result);
            var olderPayload = Assert.IsType<AppVersionResponse>(olderResult.Value);
            Assert.Equal("2.1.9", olderPayload.LatestVersion);
            Assert.Equal(219, olderPayload.BuildNumber);
        }
    }
}
