using System;
using System.Collections.Concurrent;
using System.Net;
using DLsiteMetadata.Enums;

namespace DLsiteMetadata.Proxy;

public static class ProxyHelper
{
    private static readonly ConcurrentDictionary<string, LocalProxyBridge> ActiveBridges = new();

    public static IWebProxy GetWebProxy(DLsiteMetadataSettings settings)
    {
        if (settings == null || !settings.EnableProxy || string.IsNullOrWhiteSpace(settings.ProxyHost))
            return null;

        var host = settings.ProxyHost.Trim();
        var port = settings.ProxyPort > 0 ? settings.ProxyPort : 8080;
        var username = string.IsNullOrWhiteSpace(settings.ProxyUsername) ? null : settings.ProxyUsername.Trim();
        var password = string.IsNullOrEmpty(settings.ProxyPassword) ? null : settings.ProxyPassword;

        if (settings.ProxyType == ProxyType.HTTP)
        {
            var webProxy = new WebProxy(host, port);
            if (!string.IsNullOrEmpty(username))
            {
                webProxy.Credentials = new NetworkCredential(username, password ?? string.Empty);
            }
            return webProxy;
        }

        // For HTTPS, Socks4, Socks5: use LocalProxyBridge
        var cacheKey = $"{settings.ProxyType}://{username}:{password}@{host}:{port}";

        return ActiveBridges.GetOrAdd(cacheKey, _ => new LocalProxyBridge(
            settings.ProxyType,
            host,
            port,
            username,
            password
        ));
    }

    public static void ClearBridges()
    {
        foreach (var bridge in ActiveBridges.Values)
        {
            try
            {
                bridge.Dispose();
            }
            catch
            {
                // Ignore disposal errors on shutdown
            }
        }
        ActiveBridges.Clear();
        VpnGateProxyManager.Stop();
    }
}
