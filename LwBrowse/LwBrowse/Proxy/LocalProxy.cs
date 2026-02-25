using System.Net;
using System.Net.Sockets;
using System.Text;

namespace LwBrowse.Proxy;

/// <summary>
/// Minimal HTTP/HTTPS proxy that listens on 127.0.0.1:<port> and tunnels all
/// traffic through the ObfsTunnel WebSocket connection.
///
/// How it works
/// ────────────
/// Plain HTTP  →  the proxy reads the full request, sends a "http" tunnel message,
///               awaits the "http_response" message, and writes the HTTP response
///               back to the browser.
///
/// HTTPS       →  the browser sends a CONNECT request.  The proxy sends a "connect"
///               tunnel message and, once the relay replies "connected", tells the
///               browser "200 Connection Established".  From then on raw bytes are
///               forwarded in both directions as "data" messages — the TLS handshake
///               and all subsequent encrypted traffic pass through unchanged.
/// </summary>
public sealed class LocalProxy : IDisposable
{
    private readonly ObfsTunnel _tunnel;
    private TcpListener? _listener;
    private CancellationTokenSource _cts = new();
    private bool _disposed;

    // Hop-by-hop headers that must not be forwarded to the origin server
    private static readonly HashSet<string> HopByHopHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "connection", "proxy-connection", "proxy-authorization",
        "proxy-authenticate", "te", "trailer", "transfer-encoding", "upgrade"
    };

    public LocalProxy(ObfsTunnel tunnel) => _tunnel = tunnel;

    // ── public API ────────────────────────────────────────────────────────────

    public async Task StartAsync(int port)
    {
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        await AcceptLoopAsync();
    }

    public void Stop()
    {
        _cts.Cancel();
        _listener?.Stop();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _cts.Dispose();
    }

    // ── accept loop ───────────────────────────────────────────────────────────

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                var client = await _listener!.AcceptTcpClientAsync(_cts.Token);
                client.NoDelay = true;
                _ = Task.Run(() => HandleClientAsync(client));
            }
            catch (OperationCanceledException) { break; }
            catch { /* listener error — keep running */ }
        }
    }

    // ── per-connection handler ────────────────────────────────────────────────

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            var stream = client.GetStream();
            bool keepAlive = true;

            while (keepAlive && !_cts.IsCancellationRequested)
            {
                try
                {
                    var (requestLine, headers) = await ReadHeadersAsync(stream, _cts.Token);
                    if (requestLine == null) break;

                    var parts = requestLine.Split(' ');
                    if (parts.Length < 3) break;

                    var method = parts[0];
                    var target = parts[1];
                    var version = parts[2];

                    // Read request body when Content-Length is present
                    byte[] reqBody = Array.Empty<byte>();
                    if (headers.TryGetValue("content-length", out var clStr)
                        && int.TryParse(clStr, out int cl) && cl > 0)
                    {
                        reqBody = new byte[cl];
                        await ReadExactlyAsync(stream, reqBody, _cts.Token);
                    }

                    if (method.Equals("CONNECT", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleConnectAsync(stream, target, _cts.Token);
                        keepAlive = false; // CONNECT takes over the raw stream
                    }
                    else
                    {
                        keepAlive = await HandleHttpAsync(stream, method, target, version, headers, reqBody, _cts.Token);
                    }
                }
                catch { break; }
            }
        }
    }

    // ── CONNECT (HTTPS tunnel) ────────────────────────────────────────────────

    private async Task HandleConnectAsync(
        NetworkStream clientStream, string target, CancellationToken ct)
    {
        var colonIdx = target.LastIndexOf(':');
        var host = colonIdx >= 0 ? target[..colonIdx] : target;
        var port = colonIdx >= 0 && int.TryParse(target[(colonIdx + 1)..], out int p) ? p : 443;

        var id = Guid.NewGuid().ToString("N");
        var ch = _tunnel.CreateChannel(id);

        try
        {
            if (!_tunnel.IsConnected)
            {
                await WriteAsciiAsync(clientStream, "HTTP/1.1 503 Tunnel Not Connected\r\n\r\n", ct);
                return;
            }

            await _tunnel.SendAsync(new TunnelMessage { Id = id, Type = "connect", Host = host, Port = port }, ct);

            // Wait for the relay to confirm the upstream TCP connection
            var reply = await ch.Reader.ReadAsync(ct);
            if (reply.Type != "connected")
            {
                await WriteAsciiAsync(clientStream, "HTTP/1.1 502 Bad Gateway\r\n\r\n", ct);
                return;
            }

            // Tell the browser the tunnel is open
            await WriteAsciiAsync(clientStream, "HTTP/1.1 200 Connection Established\r\n\r\n", ct);

            // Bidirectional relay between the browser TCP socket and the WebSocket tunnel
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

            var browserToRelay = Task.Run(async () =>
            {
                var buf = new byte[16384];
                try
                {
                    while (!linkedCts.Token.IsCancellationRequested)
                    {
                        int n = await clientStream.ReadAsync(buf, linkedCts.Token);
                        if (n == 0) break;
                        await _tunnel.SendAsync(new TunnelMessage
                        {
                            Id = id,
                            Type = "data",
                            Data = Convert.ToBase64String(buf, 0, n)
                        }, linkedCts.Token);
                    }
                }
                catch { }
                finally
                {
                    try { await _tunnel.SendAsync(new TunnelMessage { Id = id, Type = "close" }); } catch { }
                    linkedCts.Cancel();
                }
            });

            var relayToBrowser = Task.Run(async () =>
            {
                try
                {
                    await foreach (var msg in ch.Reader.ReadAllAsync(linkedCts.Token))
                    {
                        if (msg.Type == "data" && msg.Data != null)
                        {
                            var bytes = Convert.FromBase64String(msg.Data);
                            await clientStream.WriteAsync(bytes, linkedCts.Token);
                        }
                        else if (msg.Type == "close")
                        {
                            break;
                        }
                    }
                }
                catch { }
                finally { linkedCts.Cancel(); }
            });

            await Task.WhenAny(browserToRelay, relayToBrowser);
            linkedCts.Cancel();
            await Task.WhenAll(browserToRelay, relayToBrowser);
        }
        finally
        {
            _tunnel.RemoveChannel(id);
        }
    }

    // ── plain HTTP ────────────────────────────────────────────────────────────

    private async Task<bool> HandleHttpAsync(
        NetworkStream clientStream,
        string method, string target, string version,
        Dictionary<string, string> headers,
        byte[] reqBody,
        CancellationToken ct)
    {
        if (!_tunnel.IsConnected)
        {
            await WriteErrorResponseAsync(clientStream, 503, "Tunnel Not Connected", ct);
            return false;
        }

        // Build the clean header dict — strip hop-by-hop and proxy-specific entries
        var fwdHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in headers)
        {
            if (!HopByHopHeaders.Contains(kv.Key))
                fwdHeaders[kv.Key] = kv.Value;
        }

        var id = Guid.NewGuid().ToString("N");
        var ch = _tunnel.CreateChannel(id);
        try
        {
            await _tunnel.SendAsync(new TunnelMessage
            {
                Id = id,
                Type = "http",
                Method = method,
                Url = target,
                Headers = fwdHeaders,
                Body = reqBody.Length > 0 ? Convert.ToBase64String(reqBody) : null
            }, ct);

            // Wait for the relay response (with a generous 60-second timeout)
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(60));

            TunnelMessage resp;
            try { resp = await ch.Reader.ReadAsync(timeoutCts.Token); }
            catch (OperationCanceledException)
            {
                await WriteErrorResponseAsync(clientStream, 504, "Gateway Timeout", ct);
                return false;
            }

            if (resp.Type == "close" || resp.Type != "http_response")
            {
                await WriteErrorResponseAsync(clientStream, 502, "Bad Gateway", ct);
                return false;
            }

            // Write the HTTP response back to the browser
            var respBody = resp.Body != null ? Convert.FromBase64String(resp.Body) : Array.Empty<byte>();
            var sb = new StringBuilder();
            sb.Append($"HTTP/1.1 {resp.Status} {resp.StatusText ?? "OK"}\r\n");

            if (resp.Headers != null)
            {
                foreach (var kv in resp.Headers)
                {
                    if (HopByHopHeaders.Contains(kv.Key)) continue;
                    sb.Append($"{kv.Key}: {kv.Value}\r\n");
                }
            }
            sb.Append($"Content-Length: {respBody.Length}\r\n");
            sb.Append("Connection: keep-alive\r\n");
            sb.Append("\r\n");

            await WriteAsciiAsync(clientStream, sb.ToString(), ct);
            if (respBody.Length > 0)
                await clientStream.WriteAsync(respBody, ct);

            // Honour Connection: close from the origin or the browser request
            bool keepAlive = version.EndsWith("1.1");
            if (headers.TryGetValue("connection", out var connHeader))
                keepAlive = !connHeader.Equals("close", StringComparison.OrdinalIgnoreCase);

            return keepAlive;
        }
        finally
        {
            _tunnel.RemoveChannel(id);
        }
    }

    // ── helpers ───────────────────────────────────────────────────────────────

    /// <summary>Read the request-line and all header lines.</summary>
    private static async Task<(string? requestLine, Dictionary<string, string> headers)>
        ReadHeadersAsync(NetworkStream stream, CancellationToken ct)
    {
        var requestLine = await ReadLineAsync(stream, ct);
        if (string.IsNullOrEmpty(requestLine))
            return (null, new Dictionary<string, string>());

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            var line = await ReadLineAsync(stream, ct);
            if (line == null || line.Length == 0) break;
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        return (requestLine, headers);
    }

    /// <summary>Read one CRLF-terminated line from the stream, stripping the line ending.</summary>
    private static async Task<string?> ReadLineAsync(NetworkStream stream, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var one = new byte[1];
        while (true)
        {
            int n = await stream.ReadAsync(one, ct);
            if (n == 0) return sb.Length > 0 ? sb.ToString() : null;
            char c = (char)one[0];
            if (c == '\n') return sb.ToString().TrimEnd('\r');
            sb.Append(c);
        }
    }

    private static async Task ReadExactlyAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer, offset, buffer.Length - offset, ct);
            if (n == 0) throw new EndOfStreamException("Connection closed while reading request body.");
            offset += n;
        }
    }

    private static Task WriteAsciiAsync(Stream s, string text, CancellationToken ct)
        => s.WriteAsync(Encoding.ASCII.GetBytes(text), ct).AsTask();

    private static Task WriteErrorResponseAsync(Stream s, int status, string msg, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes($"<html><body><h1>{status} {msg}</h1></body></html>");
        var header = $"HTTP/1.1 {status} {msg}\r\nContent-Type: text/html\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        var response = Encoding.ASCII.GetBytes(header).Concat(body).ToArray();
        return s.WriteAsync(response, ct).AsTask();
    }
}
