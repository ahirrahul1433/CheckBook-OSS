using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace CheckBook.API.Configuration
{
    /// <summary>
    /// Maps explicit JSON 404 handlers for unknown /api/* and /health/* routes,
    /// ensures missing static asset files return 404, and serves Flutter Web index.html
    /// only for client-side SPA routes.
    /// </summary>
    public static class SpaRoutingExtensions
    {
        public static void MapSpaAndApiFallbacks(this WebApplication app)
        {
            ArgumentNullException.ThrowIfNull(app);

            app.Map("/api/{**catchAll}", WriteApiNotFoundAsync);
            app.Map("/health/{**catchAll}", WriteHealthNotFoundAsync);

            app.MapFallback(async context =>
            {
                var path = context.Request.Path.Value ?? string.Empty;

                if (path.Equals("/api", StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteApiNotFoundAsync(context);
                    return;
                }

                if (path.Equals("/health", StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith("/health/", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteHealthNotFoundAsync(context);
                    return;
                }

                if (Path.HasExtension(path))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                var webRoot = app.Environment.WebRootPath;
                if (string.IsNullOrWhiteSpace(webRoot))
                {
                    webRoot = Path.Combine(app.Environment.ContentRootPath, "wwwroot");
                }

                var indexPath = Path.Combine(webRoot, "index.html");
                if (!File.Exists(indexPath))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                context.Response.ContentType = "text/html; charset=utf-8";
                context.Response.Headers["Cache-Control"] = "no-cache";
                await context.Response.SendFileAsync(indexPath);
            });
        }

        private static Task WriteApiNotFoundAsync(HttpContext context)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.ContentType = "application/json; charset=utf-8";
            var payload = JsonSerializer.Serialize(new
            {
                success = false,
                message = "API endpoint not found.",
                errorCode = "NOT_FOUND"
            });
            return context.Response.WriteAsync(payload);
        }

        private static Task WriteHealthNotFoundAsync(HttpContext context)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.ContentType = "application/json; charset=utf-8";
            var payload = JsonSerializer.Serialize(new
            {
                status = "NotFound",
                message = "Health endpoint not found."
            });
            return context.Response.WriteAsync(payload);
        }
    }
}
