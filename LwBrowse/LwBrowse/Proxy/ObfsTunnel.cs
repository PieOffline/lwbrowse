using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace LwBrowse.Proxy;

/// <summary>
/// Manages a single persistent WebSocket connection to the relay server and
/// multiplexes many logical TCP streams over it using per-connection Channels.
///
/// Thread-safety: SendAsync is serialised via a SemaphoreSlim so callers on any
/// thread may safely call it concurrently.
/// </summary>
public sealed class ObfsTunnel : IDisposable
{
    private ClientWebSocket? _ws;
    private CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<string, Channel<TunnelMessage>> _channels = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private string _serverUrl = string.Empty;
    private string _authKey = string.Empty;
    private bool _disposed;

    /// <summary>Raised on the thread-pool whenever the tunnel connects or disconnects.</summary>
    public event EventHandler<bool>? ConnectionChanged;

    public bool IsConnected => _ws?.State == WebSocketState.Open;

    // ── public API ────────────────────────────────────────────────────────────

    public async Task ConnectAsync(string serverUrl, string authKey)
    {
        _serverUrl = serverUrl;
        _authKey = authKey;
        await DoConnectAsync();
    }

    /// <summary>
    /// Serialise a message to JSON and send it as a single WebSocket text frame.
    /// </summary>
    public async Task SendAsync(TunnelMessage msg, CancellationToken ct = default)
    {
        if (_ws == null || _ws.State != WebSocketState.Open)
            throw new InvalidOperationException("Tunnel not connected.");

        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(msg));

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
        await _sendLock.WaitAsync(linked.Token);
        try
        {
            await _ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, linked.Token);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>
    /// Register a channel that will receive every TunnelMessage whose Id == <paramref name="id"/>.
    /// </summary>
    public Channel<TunnelMessage> CreateChannel(string id)
    {
        var ch = Channel.CreateUnbounded<TunnelMessage>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
        _channels[id] = ch;
        return ch;
    }

    public void RemoveChannel(string id) => _channels.TryRemove(id, out _);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _ws?.Dispose();
        _cts.Dispose();
        _sendLock.Dispose();
    }

    // ── private ───────────────────────────────────────────────────────────────

    private async Task DoConnectAsync()
    {
        if (_cts.IsCancellationRequested) return;
        try
        {
            _ws?.Dispose();
            _ws = new ClientWebSocket();
            // Add a realistic browser User-Agent so the WSS upgrade looks ordinary
            _ws.Options.SetRequestHeader("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/124.0 Safari/537.36");

            var uri = new Uri(_serverUrl.TrimEnd('/') + "?key=" + Uri.EscapeDataString(_authKey));
            await _ws.ConnectAsync(uri, _cts.Token);

            ConnectionChanged?.Invoke(this, true);
            _ = ReceiveLoopAsync();
        }
        catch (Exception)
        {
            ConnectionChanged?.Invoke(this, false);
            if (!_cts.IsCancellationRequested)
            {
                await Task.Delay(5000).ConfigureAwait(false);
                _ = DoConnectAsync();
            }
        }
    }

    private async Task ReceiveLoopAsync()
    {
        var buffer = new byte[65536];
        using var msgStream = new MemoryStream();

        try
        {
            while (!_cts.IsCancellationRequested && _ws!.State == WebSocketState.Open)
            {
                var result = await _ws.ReceiveAsync(buffer, _cts.Token);

                if (result.MessageType == WebSocketMessageType.Close)
                    break;

                msgStream.Write(buffer, 0, result.Count);

                if (!result.EndOfMessage) continue;

                // Full message assembled — deserialise and dispatch
                var json = Encoding.UTF8.GetString(msgStream.GetBuffer(), 0, (int)msgStream.Length);
                msgStream.SetLength(0);

                try
                {
                    var msg = JsonSerializer.Deserialize<TunnelMessage>(json);
                    if (msg != null && !string.IsNullOrEmpty(msg.Id)
                        && _channels.TryGetValue(msg.Id, out var ch))
                    {
                        ch.Writer.TryWrite(msg);
                    }
                }
                catch { /* malformed message — ignore */ }
            }
        }
        catch (OperationCanceledException) { }
        catch { /* network error */ }

        ConnectionChanged?.Invoke(this, false);

        // Unblock all pending channels so their Tasks don't hang
        foreach (var kv in _channels)
            kv.Value.Writer.TryWrite(new TunnelMessage { Id = kv.Key, Type = "close", Error = "Tunnel disconnected" });

        // Schedule reconnect
        if (!_cts.IsCancellationRequested)
        {
            await Task.Delay(3000).ConfigureAwait(false);
            _ = DoConnectAsync();
        }
    }
}
