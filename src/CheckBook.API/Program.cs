using CheckBook.API.Configuration;
using CheckBook.API.Extensions;
using CheckBook.API.Middleware;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Common;
using CheckBook.Infrastructure;
using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Security.Services;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace CheckBook.API
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            var listenPort = RenderServerConfiguration.ResolveListenPort(builder.Configuration);
            if (listenPort.HasValue)
            {
                builder.WebHost.UseUrls($"http://0.0.0.0:{listenPort.Value}");
            }

            builder.Services.Configure<HostOptions>(options =>
            {
                options.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore;
            });

            builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
            builder.Services.AddCheckBookApiServices(builder.Configuration, builder.Environment);
            builder.Services.AddCheckBookAuth(builder.Configuration, builder.Environment);

            var app = builder.Build();

            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
                if (scope.ServiceProvider.GetService<AesGcmKeyMaterial>() != null)
                {
                    logger.LogInformation("DataProtection XML key encryption at rest (AES-256-GCM) is enabled.");
                }
                else if (!app.Environment.IsDevelopment())
                {
                    logger.LogWarning("DATA_PROTECTION_KEY is not set; DataProtection keys are persisted in PostgreSQL without XML encryption.");
                }

                await DatabaseMigrationRunner.ApplyPendingMigrationsIfEnabledAsync(
                    db,
                    app.Configuration,
                    app.Environment.IsDevelopment(),
                    logger);

                var dbOptions = scope.ServiceProvider.GetRequiredService<DbContextOptions<ApplicationDbContext>>();
                await AdminBootstrapService.BootstrapSuperAdminIfEnabledAsync(
                    dbOptions,
                    app.Configuration,
                    logger);

                await DemoCompanySeedService.SeedIfEnabledAsync(
                    scope.ServiceProvider,
                    app.Configuration,
                    logger);
            }

            app.UseForwardedHeaders();

            if (app.Environment.IsDevelopment())
            {
                app.UseSwagger();
                app.UseSwaggerUI();
            }

            app.UseMiddleware<ExceptionMiddleware>();
            app.UseCors("AllowFrontend");

            if (app.Environment.IsDevelopment())
            {
                app.UseHttpsRedirection();
            }
            else
            {
                app.UseHsts();
            }

            app.Use(async (context, next) =>
            {
                var headers = context.Response.Headers;
                headers["X-Content-Type-Options"] = "nosniff";
                headers["X-Frame-Options"] = "DENY";
                headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
                headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
                headers["Content-Security-Policy"] =
                    "default-src 'self'; script-src 'self' 'unsafe-inline' 'unsafe-eval' 'wasm-unsafe-eval' https://www.gstatic.com; style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; font-src 'self' data: https://fonts.gstatic.com; img-src 'self' data: blob:; connect-src 'self' https: http://localhost:* http://127.0.0.1:*; worker-src 'self' blob:; frame-src 'self' blob:; object-src 'none'; frame-ancestors 'none'; base-uri 'self'";
                if (context.Request.Path.StartsWithSegments("/api"))
                {
                    headers["Cache-Control"] = "no-store";
                }
                await next();
            });

            var contentTypeProvider = new FileExtensionContentTypeProvider();
            contentTypeProvider.Mappings[".mjs"] = "text/javascript";
            contentTypeProvider.Mappings[".wasm"] = "application/wasm";

            app.UseResponseCompression();
            app.UseDefaultFiles();
            app.UseStaticFiles(new StaticFileOptions
            {
                ContentTypeProvider = contentTypeProvider,
                OnPrepareResponse = ctx =>
                {
                    if (string.Equals(ctx.File.Name, "index.html", StringComparison.OrdinalIgnoreCase))
                    {
                        ctx.Context.Response.Headers["Cache-Control"] = "no-cache";
                    }
                }
            });

            app.UseAuthentication();
            app.UseAuthorization();
            app.UseRateLimiter();

            app.Use(async (context, next) =>
            {
                var executionContext = context.RequestServices.GetRequiredService<IExecutionContext>();
                if (context.User.Identity?.IsAuthenticated == true)
                {
                    var companyIdClaim = context.User.FindFirst("CompanyId")?.Value;
                    int? companyId = int.TryParse(companyIdClaim, out var cId) ? cId : null;

                    var userIdClaim = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                    int? userId = int.TryParse(userIdClaim, out var uId) ? uId : null;

                    var username = context.User.FindFirst(ClaimTypes.Name)?.Value ?? "User";
                    var role = context.User.FindFirst(ClaimTypes.Role)?.Value ?? "Viewer";

                    executionContext.Initialize(companyId, userId, ActorType.User, username, role, true);
                }
                else
                {
                    executionContext.Initialize(null, null, ActorType.User, "Anonymous", "None", false);
                }
                await next(context);
            });

            app.MapControllers();

            app.MapHealthChecks("/health/live", new HealthCheckOptions
            {
                Predicate = _ => false,
                ResponseWriter = DatabaseReadinessHealthCheck.WriteSanitizedResponseAsync
            }).AllowAnonymous();

            app.MapHealthChecks("/health/ready", new HealthCheckOptions
            {
                Predicate = check => check.Tags.Contains("ready"),
                ResponseWriter = DatabaseReadinessHealthCheck.WriteSanitizedResponseAsync
            }).AllowAnonymous();

            app.MapHealthChecks("/health", new HealthCheckOptions
            {
                Predicate = check => check.Tags.Contains("ready"),
                ResponseWriter = DatabaseReadinessHealthCheck.WriteSanitizedResponseAsync
            }).AllowAnonymous();

            if (app.Environment.IsDevelopment())
            {
                app.MapPost("/api/seed/golden-data", async (IGoldenDataSeedService seedService) =>
                {
                    await seedService.SeedGoldenDataAsync(1);
                    return Results.Ok(new { message = "Golden Data Seeded Successfully!" });
                }).RequireAuthorization("RequireSuperAdmin");
            }

            app.MapSpaAndApiFallbacks();

            await app.RunAsync();
        }
    }
}
