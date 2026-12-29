using System;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;

namespace CheckBook.API.Configuration
{
    /// <summary>
    /// Configures Render dynamic port binding and trusted reverse-proxy forwarded headers
    /// following ASP.NET Core 10 proxy security guidance.
    /// </summary>
    public static class RenderServerConfiguration
    {
        public const int DefaultRenderPort = 10000;

        public static int? ResolveListenPort(
            IConfiguration configuration,
            Func<string, string?>? getEnv = null)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            getEnv ??= Environment.GetEnvironmentVariable;

            var rawPort = getEnv("PORT");
            if (string.IsNullOrWhiteSpace(rawPort))
            {
                rawPort = configuration["PORT"];
            }

            if (!string.IsNullOrWhiteSpace(rawPort))
            {
                if (!int.TryParse(rawPort.Trim(), out var port) || port < 1 || port > 65535)
                {
                    throw new InvalidOperationException(
                        $"Invalid PORT environment variable value '{rawPort}'. Expected an integer between 1 and 65535.");
                }
                return port;
            }

            var renderFlag = getEnv("RENDER") ?? configuration["RENDER"];
            if (!string.IsNullOrWhiteSpace(renderFlag))
            {
                return DefaultRenderPort;
            }

            return null;
        }

        public static void ConfigureForwardedHeaders(
            ForwardedHeadersOptions options,
            IConfiguration configuration,
            Func<string, string?>? getEnv = null)
        {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentNullException.ThrowIfNull(configuration);
            getEnv ??= Environment.GetEnvironmentVariable;

            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = configuration.GetValue<int?>("ForwardedHeaders:ForwardLimit") ?? 2;

            // Only trust RFC1918/CGNAT private reverse-proxy ranges when running on Render
            // or explicitly enabled via ForwardedHeaders:TrustPrivateNetworks=true.
            bool isRender = !string.IsNullOrWhiteSpace(getEnv("RENDER") ?? configuration["RENDER"]);
            bool trustPrivateNetworks = configuration.GetValue<bool?>("ForwardedHeaders:TrustPrivateNetworks") ?? false;
            if (isRender || trustPrivateNetworks)
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("10.0.0.0/8"));
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("172.16.0.0/12"));
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("192.168.0.0/16"));
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("100.64.0.0/10"));
            }

            var extraProxies = configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>();
            if (extraProxies != null)
            {
                foreach (var proxy in extraProxies)
                {
                    if (IPAddress.TryParse(proxy, out var ip))
                    {
                        options.KnownProxies.Add(ip);
                    }
                }
            }

            var extraNetworks = configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>();
            if (extraNetworks != null)
            {
                foreach (var cidr in extraNetworks)
                {
                    if (System.Net.IPNetwork.TryParse(cidr, out var network))
                    {
                        options.KnownIPNetworks.Add(network);
                    }
                }
            }
        }
    }
}
