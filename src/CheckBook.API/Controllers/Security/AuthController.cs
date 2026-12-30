using System;
using System.Text.Json.Serialization;
using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.Security.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;

namespace CheckBook.API.Controllers.Security
{
    public sealed record DemoInfoResponse(
        bool Enabled,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? Username = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? Password = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? CompanyName = null);

    [Route("api/auth")]
    [ApiController]
    public class AuthController(IConfiguration configuration) : ControllerBase
    {
        private readonly IConfiguration _configuration = configuration;

        [HttpGet("demo-info")]
        [AllowAnonymous]
        public ActionResult<DemoInfoResponse> GetDemoInfo()
        {
            if (!IsPublicDemoModeEnabled(_configuration) ||
                !DemoCompanySeedService.IsDemoSeedEnabled(_configuration))
            {
                return Ok(new DemoInfoResponse(Enabled: false));
            }

            var password = _configuration["BOOTSTRAP_ADMIN_PASSWORD"];
            if (string.IsNullOrWhiteSpace(password))
            {
                return Ok(new DemoInfoResponse(Enabled: false));
            }

            var rawUsername = _configuration["BOOTSTRAP_ADMIN_USERNAME"];
            var username = string.IsNullOrWhiteSpace(rawUsername)
                ? AdminBootstrapService.DefaultBootstrapUsername
                : rawUsername.Trim();

            return Ok(new DemoInfoResponse(
                Enabled: true,
                Username: username,
                Password: password,
                CompanyName: DemoCompanySeedService.DemoCompanyName));
        }

        public static bool IsPublicDemoModeEnabled(IConfiguration configuration)
        {
            var raw = configuration["PUBLIC_DEMO_MODE"]
                ?? configuration["Seed:PublicDemoMode"];

            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            var normalized = raw.Trim();
            return string.Equals(normalized, "true", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(normalized, "1", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(normalized, "yes", StringComparison.OrdinalIgnoreCase);
        }
    }
}
