using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Administration.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using Xunit;

namespace CheckBook.Tests.Unit
{
    public class V16U141OAuthSecretsFallbackTests
    {
        [Fact]
        public void BuildAuthorizationUrl_ReadsFlatOAuthSecretsJson_WhenConfigMissing()
        {
            string tempFile = Path.Combine(Path.GetTempPath(), $"cb_oauth_flat_{Guid.NewGuid():N}.json");
            try
            {
                File.WriteAllText(tempFile, """
                {
                  "clientId": "flat-client-id.apps.googleusercontent.com",
                  "clientSecret": "flat-secret-123",
                  "redirectUri": "http://localhost:5062/api/backup/cloud/oauth/callback"
                }
                """);

                var config = new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["GoogleDrive:OAuthFilePath"] = tempFile
                    })
                    .Build();

                var client = new GoogleDriveBackupClient(
                    new HttpClient(),
                    config,
                    NullLogger<GoogleDriveBackupClient>.Instance);

                string url = client.BuildAuthorizationUrl("signed-state-token");
                Assert.Contains("client_id=flat-client-id.apps.googleusercontent.com", url);
                Assert.Contains("redirect_uri=http%3A%2F%2Flocalhost%3A5062%2Fapi%2Fbackup%2Fcloud%2Foauth%2Fcallback", url);
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
        }

        [Fact]
        public void BuildAuthorizationUrl_ReadsGoogleConsoleInstalledJson_WhenConfigMissing()
        {
            string tempFile = Path.Combine(Path.GetTempPath(), $"cb_oauth_inst_{Guid.NewGuid():N}.json");
            try
            {
                File.WriteAllText(tempFile, """
                {
                  "installed": {
                    "client_id": "installed-client-id.apps.googleusercontent.com",
                    "client_secret": "installed-secret-456",
                    "redirect_uris": ["http://localhost:5062/api/backup/cloud/oauth/callback"]
                  }
                }
                """);

                var config = new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["GoogleDrive:OAuthFilePath"] = tempFile
                    })
                    .Build();

                var client = new GoogleDriveBackupClient(
                    new HttpClient(),
                    config,
                    NullLogger<GoogleDriveBackupClient>.Instance);

                string url = client.BuildAuthorizationUrl("signed-state-token");
                Assert.Contains("client_id=installed-client-id.apps.googleusercontent.com", url);
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
        }

        [Fact]
        public void BuildAuthorizationUrl_ConfigOverridesOAuthFile()
        {
            string tempFile = Path.Combine(Path.GetTempPath(), $"cb_oauth_ovr_{Guid.NewGuid():N}.json");
            try
            {
                File.WriteAllText(tempFile, """
                {
                  "clientId": "file-client-id",
                  "clientSecret": "file-secret",
                  "redirectUri": "http://localhost:5062/api/backup/cloud/oauth/callback"
                }
                """);

                var config = new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["GoogleDrive:ClientId"] = "config-client-id",
                        ["GoogleDrive:RedirectUri"] = "http://localhost:5062/api/backup/cloud/oauth/callback",
                        ["GoogleDrive:OAuthFilePath"] = tempFile
                    })
                    .Build();

                var client = new GoogleDriveBackupClient(
                    new HttpClient(),
                    config,
                    NullLogger<GoogleDriveBackupClient>.Instance);

                string url = client.BuildAuthorizationUrl("signed-state-token");
                Assert.Contains("client_id=config-client-id", url);
                Assert.DoesNotContain("file-client-id", url);
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
        }

        [Fact]
        public void BuildAuthorizationUrl_MissingFileAndConfig_ThrowsNotConfigured()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["GoogleDrive:OAuthFilePath"] = Path.Combine(Path.GetTempPath(), $"missing_{Guid.NewGuid():N}.json")
                })
                .Build();

            var client = new GoogleDriveBackupClient(
                new HttpClient(),
                config,
                NullLogger<GoogleDriveBackupClient>.Instance);

            var ex = Assert.Throws<BusinessException>(() => client.BuildAuthorizationUrl("signed-state-token"));
            Assert.Equal("GOOGLE_DRIVE_NOT_CONFIGURED", ex.ErrorCode);
        }
    }
}