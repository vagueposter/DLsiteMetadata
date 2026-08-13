using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DLsiteMetadata.Enums;

namespace DLsiteMetadata.Proxy;

public class LocalProxyBridge : IWebProxy, IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly ProxyType _proxyType;
    private readonly string _proxyHost;
    private readonly int _proxyPort;
    private readonly string _username;
    private readonly string _password;
    private readonly Uri _proxyUri;
    private readonly ConcurrentBag<TcpClient> _activeClients = new();
    private bool _disposed;

    public LocalProxyBridge(ProxyType proxyType, string proxyHost, int proxyPort, string username = null, string password = null)
    {
        _proxyType = proxyType;
        _proxyHost = proxyHost ?? throw new ArgumentNullException(nameof(proxyHost));
        _proxyPort = proxyPort;
        _username = username;
        _password = password;

        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();

        var localPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _proxyUri = new Uri($"http://127.0.0.1:{localPort}");

        Task.Run(ListenLoopAsync);
    }

    public ICredentials Credentials
    {
        get => null;
        set { }
    }

    public Uri GetProxy(Uri destination) => _proxyUri;

    public bool IsBypassed(Uri host) => false;

    private async Task ListenLoopAsync()
    {
        while (!_cts.IsCancellationRequested && !_disposed)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                _activeClients.Add(client);
                _ = Task.Run(() => HandleClientAsync(client), _cts.Token);
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }
            catch
            {
                if (_cts.IsCancellationRequested) break;
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            NetworkStream clientStream = null;
            try
            {
                clientStream = client.GetStream();
                using var reader = new CustomHeaderReader(clientStream);

                var firstLine = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
                if (string.IsNullOrEmpty(firstLine)) return;

                var parts = firstLine.Split(' ');
                if (parts.Length < 3) return;

                var method = parts[0];
                var target = parts[1];
                var httpVersion = parts[2];

                string targetHost;
                int targetPort;

                if (method.Equals("CONNECT", StringComparison.OrdinalIgnoreCase))
                {
                    // Format: CONNECT host:port HTTP/1.1
                    var hostParts = target.Split(':');
                    targetHost = hostParts[0];
                    targetPort = hostParts.Length > 1 && int.TryParse(hostParts[1], out var p) ? p : 443;

                    // Read remaining headers until empty line
                    while (true)
                    {
                        var line = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
                        if (string.IsNullOrEmpty(line)) break;
                    }

                    // Connect upstream to proxy and perform handshake
                    var upstreamStream = await ConnectUpstreamAsync(targetHost, targetPort).ConfigureAwait(false);
                    if (upstreamStream == null) return;

                    using (upstreamStream)
                    {
                        var responseBytes = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
                        await clientStream.WriteAsync(responseBytes, 0, responseBytes.Length, _cts.Token).ConfigureAwait(false);
                        await clientStream.FlushAsync(_cts.Token).ConfigureAwait(false);

                        await RelayBidirectionalAsync(clientStream, upstreamStream, _cts.Token).ConfigureAwait(false);
                    }
                }
                else
                {
                    // Plain HTTP request: e.g. GET http://host:port/path HTTP/1.1
                    Uri targetUri;
                    if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        targetUri = new Uri(target);
                        targetHost = targetUri.Host;
                        targetPort = targetUri.Port;
                    }
                    else
                    {
                        var hostParts = target.Split(':');
                        targetHost = hostParts[0];
                        targetPort = hostParts.Length > 1 && int.TryParse(hostParts[1], out var p) ? p : 80;
                        targetUri = new Uri($"http://{target}");
                    }

                    var upstreamStream = await ConnectUpstreamAsync(targetHost, targetPort).ConfigureAwait(false);
                    if (upstreamStream == null) return;

                    using (upstreamStream)
                    {
                        var rewrittenPath = targetUri.PathAndQuery;
                        var rewrittenFirstLine = $"{method} {rewrittenPath} {httpVersion}\r\n";
                        var firstLineBytes = Encoding.ASCII.GetBytes(rewrittenFirstLine);
                        await upstreamStream.WriteAsync(firstLineBytes, 0, firstLineBytes.Length, _cts.Token).ConfigureAwait(false);

                        // Forward remaining headers
                        while (true)
                        {
                            var line = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
                            if (line == null) break;
                            var lineBytes = Encoding.ASCII.GetBytes(line + "\r\n");
                            await upstreamStream.WriteAsync(lineBytes, 0, lineBytes.Length, _cts.Token).ConfigureAwait(false);
                            if (string.IsNullOrEmpty(line)) break;
                        }

                        // Forward any unread bytes in buffer
                        var unread = reader.GetUnreadBytes();
                        if (unread.Length > 0)
                        {
                            await upstreamStream.WriteAsync(unread, 0, unread.Length, _cts.Token).ConfigureAwait(false);
                        }

                        await upstreamStream.FlushAsync(_cts.Token).ConfigureAwait(false);
                        await RelayBidirectionalAsync(clientStream, upstreamStream, _cts.Token).ConfigureAwait(false);
                    }
                }
            }
            catch
            {
                // Silently swallow client disconnects or aborted requests
            }
        }
    }

    private async Task<Stream> ConnectUpstreamAsync(string targetHost, int targetPort)
    {
        var upstreamClient = new TcpClient();
        await upstreamClient.ConnectAsync(_proxyHost, _proxyPort).ConfigureAwait(false);
        var rawStream = upstreamClient.GetStream();

        try
        {
            switch (_proxyType)
            {
                case ProxyType.Socks4:
                    await PerformSocks4HandshakeAsync(rawStream, targetHost, targetPort).ConfigureAwait(false);
                    return rawStream;

                case ProxyType.Socks5:
                    await PerformSocks5HandshakeAsync(rawStream, targetHost, targetPort).ConfigureAwait(false);
                    return rawStream;

                case ProxyType.HTTPS:
                    var sslStream = new SslStream(rawStream, false, (s, cert, chain, errors) => true);
                    await sslStream.AuthenticateAsClientAsync(_proxyHost).ConfigureAwait(false);
                    await PerformHttpConnectHandshakeAsync(sslStream, targetHost, targetPort).ConfigureAwait(false);
                    return sslStream;

                case ProxyType.HTTP:
                default:
                    await PerformHttpConnectHandshakeAsync(rawStream, targetHost, targetPort).ConfigureAwait(false);
                    return rawStream;
            }
        }
        catch
        {
            rawStream.Dispose();
            upstreamClient.Close();
            throw;
        }
    }

    private async Task PerformSocks4HandshakeAsync(Stream stream, string targetHost, int targetPort)
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        writer.Write((byte)0x04); // SOCKS version 4
        writer.Write((byte)0x01); // CONNECT command
        writer.Write((byte)(targetPort >> 8));
        writer.Write((byte)(targetPort & 0xFF));

        bool isIp = IPAddress.TryParse(targetHost, out var ipAddr) && ipAddr.AddressFamily == AddressFamily.InterNetwork;

        if (isIp)
        {
            writer.Write(ipAddr.GetAddressBytes());
            if (!string.IsNullOrEmpty(_username))
            {
                writer.Write(Encoding.ASCII.GetBytes(_username));
            }
            writer.Write((byte)0x00);
        }
        else
        {
            // SOCKS4a extension for domain names (0.0.0.1)
            writer.Write(new byte[] { 0, 0, 0, 1 });
            if (!string.IsNullOrEmpty(_username))
            {
                writer.Write(Encoding.ASCII.GetBytes(_username));
            }
            writer.Write((byte)0x00);
            writer.Write(Encoding.ASCII.GetBytes(targetHost));
            writer.Write((byte)0x00);
        }

        var packet = ms.ToArray();
        await stream.WriteAsync(packet, 0, packet.Length, _cts.Token).ConfigureAwait(false);
        await stream.FlushAsync(_cts.Token).ConfigureAwait(false);

        var response = new byte[8];
        await ReadExactAsync(stream, response, 0, 8, _cts.Token).ConfigureAwait(false);

        // Byte 1: 90 (0x5A) = Request granted
        if (response[1] != 0x5A)
        {
            throw new Exception($"SOCKS4 server rejected connection with code {response[1]}");
        }
    }

    private async Task PerformSocks5HandshakeAsync(Stream stream, string targetHost, int targetPort)
    {
        bool hasAuth = !string.IsNullOrEmpty(_username);

        // 1. Send greeting
        byte[] greeting = hasAuth
            ? [0x05, 0x02, 0x00, 0x02] // Methods: NoAuth (0x00), UserPass (0x02)
            : [0x05, 0x01, 0x00];       // Method: NoAuth (0x00)

        await stream.WriteAsync(greeting, 0, greeting.Length, _cts.Token).ConfigureAwait(false);
        await stream.FlushAsync(_cts.Token).ConfigureAwait(false);

        // 2. Read selected method
        var methodResponse = new byte[2];
        await ReadExactAsync(stream, methodResponse, 0, 2, _cts.Token).ConfigureAwait(false);

        if (methodResponse[0] != 0x05)
            throw new Exception("Invalid SOCKS5 version response from proxy.");

        var selectedMethod = methodResponse[1];

        if (selectedMethod == 0xFF)
            throw new Exception("SOCKS5 proxy rejected authentication methods.");

        // 3. Authenticate if required (RFC 1929)
        if (selectedMethod == 0x02)
        {
            if (!hasAuth)
                throw new Exception("SOCKS5 proxy requires authentication, but no credentials were provided.");

            using var authMs = new MemoryStream();
            using var authWriter = new BinaryWriter(authMs);

            authWriter.Write((byte)0x01); // Subnegotiation version
            var userBytes = Encoding.UTF8.GetBytes(_username);
            authWriter.Write((byte)userBytes.Length);
            authWriter.Write(userBytes);

            var passBytes = Encoding.UTF8.GetBytes(_password ?? string.Empty);
            authWriter.Write((byte)passBytes.Length);
            authWriter.Write(passBytes);

            var authPacket = authMs.ToArray();
            await stream.WriteAsync(authPacket, 0, authPacket.Length, _cts.Token).ConfigureAwait(false);
            await stream.FlushAsync(_cts.Token).ConfigureAwait(false);

            var authResponse = new byte[2];
            await ReadExactAsync(stream, authResponse, 0, 2, _cts.Token).ConfigureAwait(false);

            if (authResponse[1] != 0x00)
                throw new Exception("SOCKS5 proxy authentication failed (invalid username or password).");
        }

        // 4. Send CONNECT request
        using var connectMs = new MemoryStream();
        using var connectWriter = new BinaryWriter(connectMs);

        connectWriter.Write((byte)0x05); // Version 5
        connectWriter.Write((byte)0x01); // Command: CONNECT
        connectWriter.Write((byte)0x00); // Reserved

        if (IPAddress.TryParse(targetHost, out var ipAddr))
        {
            if (ipAddr.AddressFamily == AddressFamily.InterNetwork)
            {
                connectWriter.Write((byte)0x01); // IPv4
                connectWriter.Write(ipAddr.GetAddressBytes());
            }
            else if (ipAddr.AddressFamily == AddressFamily.InterNetworkV6)
            {
                connectWriter.Write((byte)0x04); // IPv6
                connectWriter.Write(ipAddr.GetAddressBytes());
            }
            else
            {
                var hostBytes = Encoding.ASCII.GetBytes(targetHost);
                connectWriter.Write((byte)0x03); // Domain name
                connectWriter.Write((byte)hostBytes.Length);
                connectWriter.Write(hostBytes);
            }
        }
        else
        {
            var hostBytes = Encoding.ASCII.GetBytes(targetHost);
            connectWriter.Write((byte)0x03); // Domain name
            connectWriter.Write((byte)hostBytes.Length);
            connectWriter.Write(hostBytes);
        }

        connectWriter.Write((byte)(targetPort >> 8));
        connectWriter.Write((byte)(targetPort & 0xFF));

        var connectPacket = connectMs.ToArray();
        await stream.WriteAsync(connectPacket, 0, connectPacket.Length, _cts.Token).ConfigureAwait(false);
        await stream.FlushAsync(_cts.Token).ConfigureAwait(false);

        // 5. Read CONNECT response
        var connectResponseHeader = new byte[4];
        await ReadExactAsync(stream, connectResponseHeader, 0, 4, _cts.Token).ConfigureAwait(false);

        if (connectResponseHeader[1] != 0x00)
        {
            var errorCode = connectResponseHeader[1];
            var errorMsg = errorCode switch
            {
                0x01 => "General SOCKS server failure",
                0x02 => "Connection not allowed by ruleset",
                0x03 => "Network unreachable",
                0x04 => "Host unreachable",
                0x05 => "Connection refused",
                0x06 => "TTL expired",
                0x07 => "Command not supported",
                0x08 => "Address type not supported",
                _ => $"Unknown error code ({errorCode})"
            };
            throw new Exception($"SOCKS5 CONNECT failed: {errorMsg}");
        }

        // Read bound address and port to clear the response buffer
        var atyp = connectResponseHeader[3];
        int boundAddrLen = atyp switch
        {
            0x01 => 4,  // IPv4
            0x04 => 16, // IPv6
            0x03 => -1, // Domain (length-prefixed)
            _ => throw new Exception($"Unsupported address type in SOCKS5 response: {atyp}")
        };

        if (boundAddrLen == -1)
        {
            var lenBuf = new byte[1];
            await ReadExactAsync(stream, lenBuf, 0, 1, _cts.Token).ConfigureAwait(false);
            boundAddrLen = lenBuf[0];
        }

        var restOfResponse = new byte[boundAddrLen + 2]; // address + 2-byte port
        await ReadExactAsync(stream, restOfResponse, 0, restOfResponse.Length, _cts.Token).ConfigureAwait(false);
    }

    private async Task PerformHttpConnectHandshakeAsync(Stream stream, string targetHost, int targetPort)
    {
        var sb = new StringBuilder();
        sb.Append($"CONNECT {targetHost}:{targetPort} HTTP/1.1\r\n");
        sb.Append($"Host: {targetHost}:{targetPort}\r\n");

        if (!string.IsNullOrEmpty(_username))
        {
            var auth = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_username}:{_password ?? string.Empty}"));
            sb.Append($"Proxy-Authorization: Basic {auth}\r\n");
        }

        sb.Append("Proxy-Connection: Keep-Alive\r\n\r\n");

        var requestBytes = Encoding.ASCII.GetBytes(sb.ToString());
        await stream.WriteAsync(requestBytes, 0, requestBytes.Length, _cts.Token).ConfigureAwait(false);
        await stream.FlushAsync(_cts.Token).ConfigureAwait(false);

        using var reader = new CustomHeaderReader(stream);
        var statusLine = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);

        if (string.IsNullOrEmpty(statusLine) || !statusLine.StartsWith("HTTP/"))
            throw new Exception("Invalid response from HTTP proxy during CONNECT handshake.");

        var parts = statusLine.Split(' ');
        if (parts.Length < 2 || !int.TryParse(parts[1], out var statusCode) || statusCode != 200)
            throw new Exception($"HTTP proxy CONNECT failed: {statusLine}");

        // Read remaining headers
        while (true)
        {
            var line = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
            if (string.IsNullOrEmpty(line)) break;
        }
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, int offset, int count, CancellationToken ct)
    {
        int totalRead = 0;
        while (totalRead < count)
        {
            int read = await stream.ReadAsync(buffer, offset + totalRead, count - totalRead, ct).ConfigureAwait(false);
            if (read <= 0)
                throw new EndOfStreamException("Unexpected end of stream while reading proxy response.");
            totalRead += read;
        }
    }

    private static async Task RelayBidirectionalAsync(Stream stream1, Stream stream2, CancellationToken ct)
    {
        var task1 = stream1.CopyToAsync(stream2, 81920, ct);
        var task2 = stream2.CopyToAsync(stream1, 81920, ct);
        await Task.WhenAny(task1, task2).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try { _cts.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }

        foreach (var client in _activeClients)
        {
            try { client.Close(); } catch { }
        }

        _cts.Dispose();
    }

    private class CustomHeaderReader(Stream stream) : IDisposable
    {
        private readonly byte[] _buffer = new byte[4096];
        private int _bufferPos;
        private int _bufferCount;

        public async Task<string> ReadLineAsync(CancellationToken ct)
        {
            var lineBytes = new MemoryStream();

            while (true)
            {
                if (_bufferPos >= _bufferCount)
                {
                    _bufferPos = 0;
                    _bufferCount = await stream.ReadAsync(_buffer, 0, _buffer.Length, ct).ConfigureAwait(false);
                    if (_bufferCount <= 0)
                    {
                        if (lineBytes.Length > 0) break;
                        return null;
                    }
                }

                byte b = _buffer[_bufferPos++];
                if (b == (byte)'\n')
                {
                    // Check if previous byte was \r
                    var arr = lineBytes.ToArray();
                    int len = arr.Length;
                    if (len > 0 && arr[len - 1] == (byte)'\r')
                        len--;
                    return Encoding.ASCII.GetString(arr, 0, len);
                }

                lineBytes.WriteByte(b);
            }

            return Encoding.ASCII.GetString(lineBytes.ToArray());
        }

        public byte[] GetUnreadBytes()
        {
            if (_bufferPos < _bufferCount)
            {
                var count = _bufferCount - _bufferPos;
                var res = new byte[count];
                Buffer.BlockCopy(_buffer, _bufferPos, res, 0, count);
                _bufferPos = _bufferCount;
                return res;
            }
            return [];
        }

        public void Dispose() => lineBytesDisposed();

        private static void lineBytesDisposed() { }
    }
}
