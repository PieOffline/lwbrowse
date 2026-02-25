'use strict';

/**
 * LwBrowse relay server
 *
 * Each client opens one persistent WSS connection.  Over that connection many
 * logical TCP streams are multiplexed using a per-stream "id" field.
 *
 * Message types (JSON):
 *
 *   Client → Server
 *   ─────────────────────────────────────────────────────────────────────────
 *   { id, type:"connect",  host, port }   — open a raw TCP socket upstream
 *   { id, type:"data",     data }         — base64 bytes → upstream socket
 *   { id, type:"close" }                  — close upstream socket
 *   { id, type:"http",     method, url, headers, body? }
 *                                         — perform a plain-HTTP request
 *
 *   Server → Client
 *   ─────────────────────────────────────────────────────────────────────────
 *   { id, type:"connected" }              — TCP connect succeeded
 *   { id, type:"data",     data }         — base64 bytes ← upstream socket
 *   { id, type:"close",    error? }       — upstream socket closed / error
 *   { id, type:"http_response", status, statusText, headers, body }
 */

const http  = require('http');
const https = require('https');
const net   = require('net');
const WebSocket = require('ws');

const PORT     = parseInt(process.env.PORT || '8080', 10);
const AUTH_KEY = process.env.AUTH_KEY || 'changeme';

// ── server ────────────────────────────────────────────────────────────────────

const wss = new WebSocket.Server({ port: PORT });

wss.on('connection', (ws, req) => {
  // ── authenticate ──────────────────────────────────────────────────────────
  const url = new URL(req.url, 'http://localhost');
  if (url.searchParams.get('key') !== AUTH_KEY) {
    ws.close(1008, 'Unauthorized');
    console.log(`[auth] rejected connection from ${req.socket.remoteAddress}`);
    return;
  }

  console.log(`[connect] client ${req.socket.remoteAddress}`);

  /** @type {Map<string, net.Socket>} */
  const sockets = new Map();   // id → upstream TCP socket

  // ── incoming messages ─────────────────────────────────────────────────────
  ws.on('message', (raw) => {
    let msg;
    try { msg = JSON.parse(raw); } catch { return; }
    if (!msg || !msg.id || !msg.type) return;

    switch (msg.type) {
      case 'connect':      handleConnect(ws, sockets, msg); break;
      case 'data':         handleData(sockets, msg);        break;
      case 'close':        handleClose(sockets, msg);       break;
      case 'http':         handleHttp(ws, msg);             break;
    }
  });

  // ── cleanup on disconnect ─────────────────────────────────────────────────
  ws.on('close', () => {
    console.log(`[disconnect] client ${req.socket.remoteAddress}`);
    for (const sock of sockets.values()) sock.destroy();
    sockets.clear();
  });

  ws.on('error', (err) => console.error('[ws error]', err.message));
});

console.log(`LwBrowse relay server listening on ws://0.0.0.0:${PORT}`);
console.log('TLS termination is handled by nginx (see docker-compose.yml).');

// ── handler functions ─────────────────────────────────────────────────────────

/**
 * Open a raw TCP connection to host:port on behalf of the client.
 * This is used by the browser's HTTPS CONNECT flow.
 */
function handleConnect(ws, sockets, msg) {
  const sock = net.createConnection({ host: msg.host, port: msg.port });

  sock.on('connect', () => {
    sockets.set(msg.id, sock);
    send(ws, { id: msg.id, type: 'connected' });
  });

  sock.on('data', (chunk) => {
    send(ws, { id: msg.id, type: 'data', data: chunk.toString('base64') });
  });

  sock.on('close', () => {
    sockets.delete(msg.id);
    send(ws, { id: msg.id, type: 'close' });
  });

  sock.on('error', (err) => {
    sockets.delete(msg.id);
    send(ws, { id: msg.id, type: 'close', error: err.message });
    sock.destroy();
  });

  // Timeout for upstream connection attempt
  sock.setTimeout(15000, () => {
    sockets.delete(msg.id);
    send(ws, { id: msg.id, type: 'close', error: 'connect timeout' });
    sock.destroy();
  });
}

/** Forward base64-encoded bytes to an open upstream socket. */
function handleData(sockets, msg) {
  const sock = sockets.get(msg.id);
  if (sock && !sock.destroyed && msg.data) {
    sock.write(Buffer.from(msg.data, 'base64'));
  }
}

/** Close an upstream socket by id. */
function handleClose(sockets, msg) {
  const sock = sockets.get(msg.id);
  if (sock) {
    sock.destroy();
    sockets.delete(msg.id);
  }
}

/**
 * Perform a plain-HTTP request and return the full response.
 * HTTPS URLs are NOT expected here — the browser uses CONNECT for those.
 */
function handleHttp(ws, msg) {
  let url;
  try { url = new URL(msg.url); }
  catch {
    send(ws, { id: msg.id, type: 'http_response', status: 400, statusText: 'Bad URL', headers: {}, body: '' });
    return;
  }

  const isHttps = url.protocol === 'https:';
  const lib = isHttps ? https : http;

  // Build clean headers — strip hop-by-hop
  const hopByHop = new Set(['connection','proxy-connection','proxy-authorization',
                             'proxy-authenticate','te','trailer','transfer-encoding','upgrade']);
  const headers = {};
  for (const [k, v] of Object.entries(msg.headers || {})) {
    if (!hopByHop.has(k.toLowerCase())) headers[k] = v;
  }
  // Ensure correct Host
  headers['host'] = url.host;

  const options = {
    hostname : url.hostname,
    port     : url.port || (isHttps ? 443 : 80),
    path     : (url.pathname || '/') + (url.search || ''),
    method   : (msg.method || 'GET').toUpperCase(),
    headers,
    timeout  : 30000,
  };

  const req = lib.request(options, (res) => {
    const chunks = [];
    res.on('data', (c) => chunks.push(c));
    res.on('end', () => {
      const raw = Buffer.concat(chunks);
      const respHeaders = {};
      for (const [k, v] of Object.entries(res.headers)) {
        if (k.toLowerCase() === 'transfer-encoding') continue;   // we set Content-Length
        respHeaders[k] = Array.isArray(v) ? v.join(', ') : v;
      }
      send(ws, {
        id: msg.id,
        type: 'http_response',
        status: res.statusCode,
        statusText: res.statusMessage,
        headers: respHeaders,
        body: raw.toString('base64'),
      });
    });
  });

  req.on('timeout', () => {
    req.destroy();
    send(ws, { id: msg.id, type: 'http_response', status: 504, statusText: 'Gateway Timeout', headers: {}, body: '' });
  });

  req.on('error', (err) => {
    send(ws, { id: msg.id, type: 'http_response', status: 502, statusText: err.message, headers: {}, body: '' });
  });

  if (msg.body) req.write(Buffer.from(msg.body, 'base64'));
  req.end();
}

// ── utility ───────────────────────────────────────────────────────────────────

function send(ws, msg) {
  if (ws.readyState === WebSocket.OPEN) {
    ws.send(JSON.stringify(msg));
  }
}
