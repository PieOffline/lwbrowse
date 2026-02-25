using System.Text.Json.Serialization;

namespace LwBrowse.Proxy;

/// <summary>
/// JSON message sent over the WebSocket tunnel between the local proxy and the relay server.
///
/// Obfuscation principle (Everest-style):
///   All browser traffic is wrapped inside standard WebSocket frames over TLS (wss://).
///   To a passive observer / DPI engine the connection looks like ordinary HTTPS +
///   WebSocket traffic to a legitimate domain — there is no VPN-specific handshake or
///   port number to fingerprint.
/// </summary>
public sealed class TunnelMessage
{
    /// <summary>Unique connection identifier used to multiplex many TCP streams over one WebSocket.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// Message type:
    ///   connect      – open a new TCP connection to host:port on the relay
    ///   connected    – relay confirms the TCP connection was established
    ///   data         – bidirectional chunk of raw bytes (base64-encoded)
    ///   close        – either side is closing this connection
    ///   http         – relay: make a plain-HTTP request and return the response
    ///   http_response – relay response to an http message
    /// </summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    // ── connect ───────────────────────────────────────────────────────────────
    [JsonPropertyName("host")]
    public string? Host { get; set; }

    [JsonPropertyName("port")]
    public int Port { get; set; }

    // ── data / close ─────────────────────────────────────────────────────────
    /// <summary>Base64-encoded raw bytes.</summary>
    [JsonPropertyName("data")]
    public string? Data { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }

    // ── http ──────────────────────────────────────────────────────────────────
    [JsonPropertyName("method")]
    public string? Method { get; set; }

    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("headers")]
    public Dictionary<string, string>? Headers { get; set; }

    /// <summary>Base64-encoded request/response body.</summary>
    [JsonPropertyName("body")]
    public string? Body { get; set; }

    // ── http_response ─────────────────────────────────────────────────────────
    [JsonPropertyName("status")]
    public int Status { get; set; }

    [JsonPropertyName("statusText")]
    public string? StatusText { get; set; }
}
