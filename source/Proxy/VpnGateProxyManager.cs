using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DLsiteMetadata.Enums;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;

namespace DLsiteMetadata.Proxy;

/// <summary>
///     Manages the bundled <c>proxygate.exe</c> userspace VPN-to-SOCKS5 bridge configured for Japanese VPNGate nodes.
/// </summary>
public static class VpnGateProxyManager
{
    private const string VpnGateSourceUrl = "https://www.vpngate.net/api/iphone/";
    private const string JapanFilterExpression = "node.countryShort === \"JP\" && node.pingMs > 0";

    private static readonly SemaphoreSlim SyncLock = new(1, 1);
    private static Process _process;
    private static LocalProxyBridge _bridge;
    private static TaskCompletionSource<bool> _vpnActiveTcs;
    private static int _socksPort;
    private static string _dataDirectory;

    public static void SetDataDirectory(string path)
    {
        if (!string.IsNullOrWhiteSpace(path))
            _dataDirectory = path;
    }

    public static void WarmUpInBackground(ILogger logger = null)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await GetProxyAsync(logger).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger?.Warn(ex, "Background VPNGate warm-up failed.");
            }
        });
    }

    public static async Task<IWebProxy> GetProxyAsync(ILogger logger = null, CancellationToken cancellationToken = default)
    {
        await SyncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_process != null && !_process.HasExited && _bridge != null)
                return _bridge;

            StopInternal();

            var exePath = ResolveExecutablePath();
            if (!File.Exists(exePath))
                throw new FileNotFoundException($"Bundled VPNGate helper binary was not found at '{exePath}'.", exePath);

            var dataDir = GetDataDirectory();
            Directory.CreateDirectory(dataDir);

            var configPath = Path.Combine(dataDir, "config.json");
            var dbPath = Path.Combine(dataDir, "proxygate.db");

            _socksPort = GetFreeLoopbackPort();
            var webPort = GetFreeLoopbackPort();

            if (!File.Exists(configPath))
            {
                await BootstrapConfigFileAsync(exePath, dataDir, configPath, dbPath, _socksPort, webPort, cancellationToken)
                    .ConfigureAwait(false);
            }

            var rawJson = File.ReadAllText(configPath, Encoding.UTF8);
            var patchedJson = PatchConfigJson(rawJson, _socksPort, webPort);
            configPath.WriteFileAllTextUtf8(patchedJson);

            _vpnActiveTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var process = StartProxyGateProcess(exePath, dataDir, configPath, dbPath, _socksPort, webPort, logger, _vpnActiveTcs);
            _process = process;

            await WaitForPortAsync(_socksPort, process, TimeSpan.FromSeconds(30), cancellationToken)
                .ConfigureAwait(false);
            await WaitForVpnActiveAsync(_vpnActiveTcs.Task, process, TimeSpan.FromSeconds(60), cancellationToken)
                .ConfigureAwait(false);

            _bridge = new LocalProxyBridge(ProxyType.Socks5, "127.0.0.1", _socksPort);
            return _bridge;
        }
        catch
        {
            StopInternal();
            throw;
        }
        finally
        {
            SyncLock.Release();
        }
    }

    public static void Stop()
    {
        if (!SyncLock.Wait(TimeSpan.FromSeconds(5)))
        {
            StopInternal();
            return;
        }

        try
        {
            StopInternal();
        }
        finally
        {
            SyncLock.Release();
        }
    }

    internal static string PatchConfigJson(string json, int socksPort, int webPort)
    {
        var root = JObject.Parse(json);
        root["sourceUrl"] = VpnGateSourceUrl;
        root["filterExpression"] = JapanFilterExpression;
        root["fallbackToDirect"] = false;
        root["selectionMode"] = "speed";
        root["connectTimeout"] = "8s";
        root["protocolPriority"] = new JArray("softether_https", "openvpn_tcp", "openvpn_udp", "sstp", "l2tp");

        if (root["socks5"] is not JObject socks5)
        {
            socks5 = new JObject();
            root["socks5"] = socks5;
        }
        socks5["listenAddress"] = $"127.0.0.1:{socksPort}";

        if (root["web"] is not JObject web)
        {
            web = new JObject();
            root["web"] = web;
        }
        web["listenAddress"] = $"127.0.0.1:{webPort}";

        return root.ToString(Formatting.Indented);
    }

    private static string ResolveExecutablePath()
    {
        var baseDir = Path.GetDirectoryName(typeof(VpnGateProxyManager).Assembly.Location)
                      ?? AppDomain.CurrentDomain.BaseDirectory;
        return Path.Combine(baseDir, "Resources", "proxygate.exe");
    }

    private static string GetDataDirectory()
    {
        if (!string.IsNullOrWhiteSpace(_dataDirectory))
            return _dataDirectory;

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DLsiteMetadata",
            "proxygate");
    }

    private static int GetFreeLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task BootstrapConfigFileAsync(
        string exePath,
        string dataDir,
        string configPath,
        string dbPath,
        int socksPort,
        int webPort,
        CancellationToken cancellationToken)
    {
        using var bootstrap = StartProxyGateProcess(exePath, dataDir, configPath, dbPath, socksPort, webPort, null);
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!File.Exists(configPath) && !bootstrap.HasExited && DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            }

            if (!File.Exists(configPath))
                throw new InvalidOperationException("proxygate.exe did not generate config.json on startup.");
        }
        finally
        {
            KillProcessSafely(bootstrap);
        }
    }

    private static Process StartProxyGateProcess(
        string exePath,
        string workingDir,
        string configPath,
        string dbPath,
        int socksPort,
        int webPort,
        ILogger logger,
        TaskCompletionSource<bool> vpnActiveTcs = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = $"-config \"{configPath}\"",
            WorkingDirectory = workingDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        psi.EnvironmentVariables["PROXYGATE_SOCKS5_LISTEN_ADDRESS"] = $"127.0.0.1:{socksPort}";
        psi.EnvironmentVariables["PROXYGATE_WEB_LISTEN_ADDRESS"] = $"127.0.0.1:{webPort}";
        psi.EnvironmentVariables["PROXYGATE_DATABASE_PATH"] = dbPath;

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => HandleProcessOutput(e.Data, logger, vpnActiveTcs);
        process.ErrorDataReceived += (_, e) => HandleProcessOutput(e.Data, logger, vpnActiveTcs);

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private static void HandleProcessOutput(string line, ILogger logger, TaskCompletionSource<bool> vpnActiveTcs)
    {
        if (string.IsNullOrWhiteSpace(line))
            return;

        logger?.Debug($"[proxygate] {line}");

        if (vpnActiveTcs != null &&
            (line.IndexOf("[vpn] active node=", StringComparison.OrdinalIgnoreCase) >= 0 ||
             (line.IndexOf("[vpn] health ", StringComparison.OrdinalIgnoreCase) >= 0 &&
              line.IndexOf("ok=true", StringComparison.OrdinalIgnoreCase) >= 0)))
        {
            vpnActiveTcs.TrySetResult(true);
        }
    }

    private static async Task WaitForVpnActiveAsync(
        Task<bool> vpnActiveTask,
        Process process,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (vpnActiveTask.IsCompleted)
                return;

            if (process.HasExited)
                throw new InvalidOperationException($"proxygate.exe exited prematurely with code {process.ExitCode}.");

            var completed = await Task.WhenAny(vpnActiveTask, Task.Delay(250, cancellationToken)).ConfigureAwait(false);
            if (completed == vpnActiveTask)
                return;
        }

        throw new TimeoutException("Timed out waiting for proxygate.exe to establish an active Japanese VPN session.");
    }

    private static async Task WaitForPortAsync(
        int port,
        Process process,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (process.HasExited)
                throw new InvalidOperationException($"proxygate.exe exited prematurely with code {process.ExitCode}.");

            try
            {
                using var client = new TcpClient();
                var connectTask = client.ConnectAsync(IPAddress.Loopback, port);
                var completed = await Task.WhenAny(connectTask, Task.Delay(500, cancellationToken)).ConfigureAwait(false);
                if (completed == connectTask && client.Connected)
                    return;
            }
            catch
            {
                // Port not listening yet
            }

            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"Timed out waiting for proxygate.exe SOCKS5 listener on port {port}.");
    }

    private static void StopInternal()
    {
        if (_bridge != null)
        {
            try
            {
                _bridge.Dispose();
            }
            catch
            {
                // Ignore disposal errors
            }
            _bridge = null;
        }

        if (_process != null)
        {
            KillProcessSafely(_process);
            _process.Dispose();
            _process = null;
        }

        _vpnActiveTcs?.TrySetCanceled();
        _vpnActiveTcs = null;
        _socksPort = 0;
    }

    private static void KillProcessSafely(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill();
                process.WaitForExit(2000);
            }
        }
        catch
        {
            // Ignore process termination errors
        }
    }
}

file static class FileExtensions
{
    public static void WriteFileAllTextUtf8(this string path, string contents) =>
        File.WriteAllText(path, contents, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
}
