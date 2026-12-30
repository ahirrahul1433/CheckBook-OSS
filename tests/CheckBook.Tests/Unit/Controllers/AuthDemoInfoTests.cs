using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using CheckBook.API.Controllers.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace CheckBook.Tests.Unit.Controllers
{
    public class AuthDemoInfoTests
    {
        private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

        [Fact]
        public void GetDemoInfo_HasAllowAnonymousAttribute()
        {
            var method = typeof(AuthController).GetMethod(nameof(AuthController.GetDemoInfo));
            Assert.NotNull(method);
            Assert.NotNull(method!.GetCustomAttribute<AllowAnonymousAttribute>());
        }

        [Fact]
        public void GetDemoInfo_DefaultsToDisabled_AndOmitsCredentialsFromJson()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>())
                .Build();

            var controller = new AuthController(config);
            var ok = Assert.IsType<OkObjectResult>(controller.GetDemoInfo().Result);
            var payload = Assert.IsType<DemoInfoResponse>(ok.Value);

            Assert.False(payload.Enabled);
            Assert.Null(payload.Username);
            Assert.Null(payload.Password);
            Assert.Null(payload.CompanyName);

            var json = JsonSerializer.Serialize(payload, WebJsonOptions);
            Assert.Equal("{\"enabled\":false}", json);
        }

        [Theory]
        [InlineData("true", "false", "StrongDemoPassword_24PlusChars!")]
        [InlineData("false", "true", "StrongDemoPassword_24PlusChars!")]
        [InlineData(null, "true", "StrongDemoPassword_24PlusChars!")]
        [InlineData("true", null, "StrongDemoPassword_24PlusChars!")]
        [InlineData("true", "true", null)]
        [InlineData("true", "true", "")]
        [InlineData("true", "true", "   ")]
        public void GetDemoInfo_RemainsDisabled_UnlessBothFlagsAndPasswordAreSet(
            string? publicDemoMode,
            string? seedDemoCompany,
            string? bootstrapPassword)
        {
            var values = new Dictionary<string, string?>();
            if (publicDemoMode != null) values["PUBLIC_DEMO_MODE"] = publicDemoMode;
            if (seedDemoCompany != null) values["SEED_DEMO_COMPANY"] = seedDemoCompany;
            if (bootstrapPassword != null) values["BOOTSTRAP_ADMIN_PASSWORD"] = bootstrapPassword;

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(values)
                .Build();

            var controller = new AuthController(config);
            var ok = Assert.IsType<OkObjectResult>(controller.GetDemoInfo().Result);
            var payload = Assert.IsType<DemoInfoResponse>(ok.Value);

            Assert.False(payload.Enabled);
            Assert.Null(payload.Username);
            Assert.Null(payload.Password);
            Assert.Null(payload.CompanyName);
        }

        [Fact]
        public void GetDemoInfo_ReturnsDemoCredentials_WhenBothFlagsAndPasswordAreConfigured()
        {
            const string demoPassword = "DemoOnlyPassword_AtLeast24Chars!";
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PUBLIC_DEMO_MODE"] = "true",
                    ["SEED_DEMO_COMPANY"] = "true",
                    ["BOOTSTRAP_ADMIN_PASSWORD"] = demoPassword
                })
                .Build();

            var controller = new AuthController(config);
            var ok = Assert.IsType<OkObjectResult>(controller.GetDemoInfo().Result);
            var payload = Assert.IsType<DemoInfoResponse>(ok.Value);

            Assert.True(payload.Enabled);
            Assert.Equal("superadmin", payload.Username);
            Assert.Equal(demoPassword, payload.Password);
            Assert.Equal("Demo Traders", payload.CompanyName);
        }

        [Fact]
        public void GetDemoInfo_RespectsCustomBootstrapUsername()
        {
            const string demoPassword = "DemoOnlyPassword_AtLeast24Chars!";
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PUBLIC_DEMO_MODE"] = "true",
                    ["SEED_DEMO_COMPANY"] = "true",
                    ["BOOTSTRAP_ADMIN_USERNAME"] = "  demoadmin  ",
                    ["BOOTSTRAP_ADMIN_PASSWORD"] = demoPassword
                })
                .Build();

            var controller = new AuthController(config);
            var ok = Assert.IsType<OkObjectResult>(controller.GetDemoInfo().Result);
            var payload = Assert.IsType<DemoInfoResponse>(ok.Value);

            Assert.True(payload.Enabled);
            Assert.Equal("demoadmin", payload.Username);
            Assert.Equal(demoPassword, payload.Password);
            Assert.Equal("Demo Traders", payload.CompanyName);
        }
    }
}
