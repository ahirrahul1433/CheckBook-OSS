using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CheckBook.API.Configuration
{
    /// <summary>
    /// Verifies relational database connectivity for /health/ready without exposing
    /// connection strings, credentials, or internal stack traces.
    /// </summary>
    public sealed class DatabaseReadinessHealthCheck(ApplicationDbContext dbContext) : IHealthCheck
    {
        private readonly ApplicationDbContext _dbContext = dbContext;

        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            try
            {
                if (!_dbContext.Database.IsRelational())
                {
                    return HealthCheckResult.Healthy("In-memory database ready.");
                }

                var canConnect = await _dbContext.Database.CanConnectAsync(cancellationToken);
                return canConnect
                    ? HealthCheckResult.Healthy("PostgreSQL connection ready.")
                    : HealthCheckResult.Unhealthy("PostgreSQL connection check returned false.");
            }
            catch (Exception)
            {
                return HealthCheckResult.Unhealthy("PostgreSQL connectivity check failed.");
            }
        }

        public static Task WriteSanitizedResponseAsync(HttpContext httpContext, HealthReport report)
        {
            httpContext.Response.ContentType = "application/json; charset=utf-8";

            var payload = new
            {
                status = report.Status.ToString(),
                totalDurationMs = Math.Round(report.TotalDuration.TotalMilliseconds, 2),
                checks = report.Entries.Select(e => new
                {
                    name = e.Key,
                    status = e.Value.Status.ToString(),
                    description = e.Value.Description
                })
            };

            return httpContext.Response.WriteAsync(JsonSerializer.Serialize(payload));
        }
    }
}
