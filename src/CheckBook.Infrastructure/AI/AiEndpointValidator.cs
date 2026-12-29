using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Domain.AI;
using CheckBook.Domain.Common.Exceptions;

namespace CheckBook.Infrastructure.AI
{
    public static class AiEndpointValidator
    {
        public static readonly HttpRequestOptionsKey<bool> AllowLoopbackLocalOllamaOptionKey =
            new("CheckBook.AllowLoopbackLocalOllama");

        internal static readonly HttpRequestOptionsKey<bool> AllowServerDockerHostOllamaOptionKey =
            new("CheckBook.AllowServerDockerHostOllama");

        private static readonly IPAddress AwsEc2Ipv6MetadataIp = IPAddress.Parse("fd00:ec2::254");

        public static string? ValidateAndNormalize(
            AiProviderType provider,
            string? endpointUrl,
            bool allowServerLoopback = false,
            bool allowServerDockerHost = false)
        {
            if (string.IsNullOrWhiteSpace(endpointUrl))
                return null;

            var trimmed = endpointUrl.Trim();
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
                throw new BusinessException("CustomEndpointUrl must be a valid absolute URL.");

            if (provider == AiProviderType.Ollama)
            {
                if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                {
                    throw new BusinessException("Ollama endpoint URL must use http:// or https://.");
                }
            }
            else if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new BusinessException("External AI provider CustomEndpointUrl must use https://.");
            }

            if (uri.Port <= 0 || uri.Port > 65535)
                throw new BusinessException("CustomEndpointUrl specifies an invalid port.");

            var host = uri.DnsSafeHost;
            if (string.IsNullOrWhiteSpace(host))
                throw new BusinessException("CustomEndpointUrl must specify a valid host.");

            if (string.Equals(host, "metadata.google.internal", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(host, "metadata", StringComparison.OrdinalIgnoreCase))
            {
                throw new BusinessException("AI endpoint cannot target cloud metadata hostnames.");
            }

            bool trustServerLoopback = provider == AiProviderType.Ollama && allowServerLoopback;
            bool trustServerDockerHost =
                provider == AiProviderType.Ollama &&
                allowServerDockerHost &&
                string.Equals(host, "host.docker.internal", StringComparison.OrdinalIgnoreCase);

            bool isLoopbackHost =
                string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);

            if (trustServerDockerHost)
            {
                // Permitted ONLY for server-configured Ollama (Ai:OllamaBaseUrl) in Docker compose.
            }
            else if (trustServerLoopback && isLoopbackHost)
            {
                // Permitted ONLY for server-configured loopback Ollama.
            }
            else if (isLoopbackHost ||
                     host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase) ||
                     host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
            {
                throw new BusinessException("CustomEndpointUrl cannot target localhost or internal hostnames.");
            }

            if (IPAddress.TryParse(host, out var ip))
            {
                if (IsAlwaysBlockedMetadataOrMulticastIp(ip) || IsLinkLocalIp(ip))
                    throw new BusinessException("AI endpoint cannot target cloud metadata, link-local, unspecified, or multicast IP addresses.");

                if (!trustServerLoopback && IsBlockedIpAddress(ip))
                    throw new BusinessException("CustomEndpointUrl cannot target loopback, link-local, or private network IP addresses.");

                if (trustServerLoopback && IsBlockedIpAddress(ip) && !IsLoopbackIp(ip))
                    throw new BusinessException("Server Ollama endpoint cannot target non-loopback private or link-local IP addresses.");
            }

            return trimmed.TrimEnd('/');
        }

        public static async Task<string?> ValidateAndNormalizeAsync(
            AiProviderType provider,
            string? endpointUrl,
            CancellationToken ct = default,
            Func<string, CancellationToken, Task<IPAddress[]>>? resolveHostAsync = null,
            bool allowServerLoopback = false,
            bool allowServerDockerHost = false)
        {
            var normalized = ValidateAndNormalize(provider, endpointUrl, allowServerLoopback, allowServerDockerHost);
            if (normalized == null)
                return null;

            var uri = new Uri(normalized);
            var host = uri.DnsSafeHost;

            if (IPAddress.TryParse(host, out _))
            {
                return normalized;
            }

            IPAddress[] addresses;
            try
            {
                addresses = resolveHostAsync != null
                    ? await resolveHostAsync(host, ct)
                    : await Dns.GetHostAddressesAsync(host, ct);
            }
            catch (SocketException ex)
            {
                throw new BusinessException($"CustomEndpointUrl host '{host}' could not be resolved: {ex.Message}");
            }

            if (addresses.Length == 0)
            {
                throw new BusinessException($"CustomEndpointUrl host '{host}' did not resolve to any IP address.");
            }

            bool trustServerLoopback = provider == AiProviderType.Ollama && allowServerLoopback;
            bool trustServerDockerHost =
                provider == AiProviderType.Ollama &&
                allowServerDockerHost &&
                string.Equals(host, "host.docker.internal", StringComparison.OrdinalIgnoreCase);

            foreach (var addr in addresses)
            {
                if (IsAlwaysBlockedMetadataOrMulticastIp(addr) || IsLinkLocalIp(addr))
                {
                    throw new BusinessException("AI endpoint cannot resolve to cloud metadata, link-local, unspecified, or multicast IP addresses.");
                }

                if (IsBlockedIpAddress(addr))
                {
                    if (trustServerLoopback && IsLoopbackIp(addr))
                        continue;
                    if (trustServerDockerHost && IsPrivateOrLoopbackContainerIp(addr))
                        continue;

                    throw new BusinessException("CustomEndpointUrl cannot resolve to loopback, link-local, or private network IP addresses.");
                }
            }

            return normalized;
        }

        public static SocketsHttpHandler CreateSafeSocketsHttpHandler(
            Func<string, CancellationToken, Task<IPAddress[]>>? resolveHostAsync = null)
        {
            return new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                ConnectCallback = async (context, cancellationToken) =>
                {
                    var request = context.InitialRequestMessage;
                    var allowLoopbackLocalOllama =
                        request != null &&
                        request.Options.TryGetValue(AllowLoopbackLocalOllamaOptionKey, out var allowed) &&
                        allowed;
                    var allowServerDockerHostOllama =
                        request != null &&
                        request.Options.TryGetValue(AllowServerDockerHostOllamaOptionKey, out var dockerAllowed) &&
                        dockerAllowed;

                    var host = context.DnsEndPoint.Host;
                    var port = context.DnsEndPoint.Port;
                    bool isServerDockerHost =
                        allowServerDockerHostOllama &&
                        string.Equals(host, "host.docker.internal", StringComparison.OrdinalIgnoreCase);

                    IPAddress[] addresses;
                    if (IPAddress.TryParse(host, out var literalIp))
                    {
                        addresses = [literalIp];
                    }
                    else
                    {
                        addresses = resolveHostAsync != null
                            ? await resolveHostAsync(host, cancellationToken)
                            : await Dns.GetHostAddressesAsync(host, cancellationToken);
                    }

                    if (addresses.Length == 0)
                    {
                        throw new BusinessException($"AI endpoint host '{host}' did not resolve to any IP address.");
                    }

                    var validatedIps = new System.Collections.Generic.List<IPAddress>(addresses.Length);
                    foreach (var addr in addresses)
                    {
                        if (IsAlwaysBlockedMetadataOrMulticastIp(addr) || IsLinkLocalIp(addr))
                        {
                            throw new BusinessException("AI endpoint resolved to a blocked cloud metadata, link-local, unspecified, or multicast IP address.");
                        }

                        if (IsBlockedIpAddress(addr))
                        {
                            if (allowLoopbackLocalOllama && IsLoopbackIp(addr))
                            {
                                validatedIps.Add(addr);
                                continue;
                            }

                            if (isServerDockerHost && IsPrivateOrLoopbackContainerIp(addr))
                            {
                                validatedIps.Add(addr);
                                continue;
                            }

                            throw new BusinessException("AI endpoint resolved to a blocked loopback, link-local, or private network IP address.");
                        }

                        validatedIps.Add(addr);
                    }

                    // Pin connection strictly to the validated resolved IP address(es), preventing DNS rebinding.
                    Exception? lastEx = null;
                    foreach (var pinnedIp in validatedIps)
                    {
                        var socket = new Socket(pinnedIp.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                        try
                        {
                            await socket.ConnectAsync(pinnedIp, port, cancellationToken);
                            return new NetworkStream(socket, ownsSocket: true);
                        }
                        catch (Exception ex) when (ex is SocketException && !cancellationToken.IsCancellationRequested)
                        {
                            socket.Dispose();
                            lastEx = ex;
                        }
                        catch
                        {
                            socket.Dispose();
                            throw;
                        }
                    }

                    throw lastEx ?? new SocketException((int)SocketError.HostUnreachable);
                }
            };
        }

        private static bool IsLinkLocalIp(IPAddress ip)
        {
            if (ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();

            if (ip.IsIPv6LinkLocal)
                return true;

            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                var bytes = ip.GetAddressBytes();
                return bytes[0] == 169 && bytes[1] == 254;
            }

            return false;
        }

        private static bool IsPrivateOrLoopbackContainerIp(IPAddress ip)
        {
            if (IsLoopbackIp(ip))
                return true;

            if (ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();

            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                var bytes = ip.GetAddressBytes();
                if (bytes[0] == 10) return true;
                if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) return true;
                if (bytes[0] == 192 && bytes[1] == 168) return true;
                if (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127) return true;
            }
            else if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                var bytes = ip.GetAddressBytes();
                if ((bytes[0] & 0xFE) == 0xFC) return true;
            }

            return false;
        }

        public static bool IsLoopbackEndpoint(string endpointUrl)
        {
            if (!Uri.TryCreate(endpointUrl, UriKind.Absolute, out var uri))
                return false;

            var host = uri.DnsSafeHost;
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
                return true;

            return IPAddress.TryParse(host, out var ip) && IsLoopbackIp(ip);
        }

        private static bool IsLoopbackIp(IPAddress ip)
        {
            if (IPAddress.IsLoopback(ip))
                return true;

            if (ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();

            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                var bytes = ip.GetAddressBytes();
                return bytes[0] == 127;
            }

            return false;
        }

        public static bool IsAlwaysBlockedMetadataOrMulticastIp(IPAddress ip)
        {
            if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(AwsEc2Ipv6MetadataIp))
                return true;

            if (ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();

            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                var bytes = ip.GetAddressBytes();
                // 0.0.0.0/8 (unspecified)
                if (bytes[0] == 0)
                    return true;
                // 169.254.0.0/16 (link-local / cloud metadata)
                if (bytes[0] == 169 && bytes[1] == 254)
                    return true;
                // 224.0.0.0/4 (multicast) and 240.0.0.0/4 (reserved)
                if (bytes[0] >= 224)
                    return true;
            }
            else if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6Teredo)
                    return true;

                var bytes = ip.GetAddressBytes();
                // fd00:ec2::/32 (EC2 metadata / unique local metadata)
                if (bytes[0] == 0xFD && bytes[1] == 0x00 && bytes[2] == 0x0E && bytes[3] == 0xC2)
                    return true;
            }

            return false;
        }

        public static bool IsBlockedIpAddress(IPAddress ip)
        {
            if (IsLoopbackIp(ip) || IsAlwaysBlockedMetadataOrMulticastIp(ip))
                return true;

            if (ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();

            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                var bytes = ip.GetAddressBytes();
                // 10.0.0.0/8 (RFC1918)
                if (bytes[0] == 10)
                    return true;
                // 100.64.0.0/10 (CGNAT)
                if (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)
                    return true;
                // 172.16.0.0/12 (RFC1918)
                if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                    return true;
                // 192.168.0.0/16 (RFC1918)
                if (bytes[0] == 192 && bytes[1] == 168)
                    return true;
            }
            else if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                var bytes = ip.GetAddressBytes();
                // fc00::/7 Unique Local Address
                if ((bytes[0] & 0xFE) == 0xFC)
                    return true;
            }

            return false;
        }
    }
}
