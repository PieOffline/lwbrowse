# LwBrowse

A lightweight Windows browser built with **C# / .NET 6 WinForms** and **WebView2**
(Chromium rendering engine, ships with Microsoft Edge).

All traffic is obfuscated using an **Everest-style protocol**: every HTTP and HTTPS
request is tunnelled inside a standard **WebSocket-over-TLS (`wss://`)** connection to
a relay server you host on your own hardware. To passive observers and DPI engines the
traffic looks identical to any normal HTTPS + WebSocket application.

```
┌─────────────┐   HTTP/CONNECT   ┌───────────────┐   wss://   ┌────────────────────┐
│  WebView2   │ ──────────────▶  │  LocalProxy   │ ─────────▶ │  Relay (Pi 5)      │
│ (browser)   │ ◀──────────────  │  127.0.0.1    │ ◀───────── │  nginx + Node.js   │
└─────────────┘   localhost:8877 └───────────────┘            └────────────────────┘
                                                                        │
                                                                        ▼
                                                                    Internet
```

---

## Quick start — browser (Windows)

### Prerequisites
| Requirement | Notes |
|---|---|
| Visual Studio 2022 | Community edition is free |
| .NET 6 SDK | Included with VS 2022 |
| Microsoft Edge / WebView2 Runtime | Pre-installed on Windows 10/11 |

### Steps

1. **Open the solution**
   ```
   LwBrowse\LwBrowse.sln
   ```
   Visual Studio will restore the single NuGet package (`Microsoft.Web.WebView2`)
   automatically on first build.

2. **Press F5** (Debug) or Ctrl+Shift+B then run the Release build from
   `LwBrowse\LwBrowse\bin\Release\net6.0-windows\LwBrowse.exe`.

3. Click **⚙ (Settings)** in the top-right corner and set:
   - **Server WSS URL** → `wss://746759743.xyz/ws`
   - **Auth Key** → the `AUTH_KEY` you configured on the server (see below)

4. Restart LwBrowse. The status bar shows **🟢 Tunnel connected** when ready.

---

## Quick start — relay server (Raspberry Pi 5)

See **[SERVER_SETUP.md](SERVER_SETUP.md)** for the full step-by-step guide.

The short version:

```bash
# 1. Install Docker + certbot on the Pi
# 2. Get a TLS certificate for your domain
sudo certbot certonly --standalone -d 746759743.xyz

# 3. Clone this repo onto the Pi, go to the server directory
cd server
cp .env.example .env
# Edit .env and set a strong AUTH_KEY
nano .env

# 4. Start everything
docker compose up -d
```

---

## Project layout

```
LwBrowse/                   C# Visual Studio 2022 solution
  LwBrowse.sln
  LwBrowse/
    Program.cs              Entry point
    MainForm.cs             Browser window (WebView2 + nav bar)
    SettingsForm.cs         Settings dialog
    BrowserSettings.cs      Persisted settings (~/.config/LwBrowse)
    Proxy/
      TunnelMessage.cs      JSON message schema
      ObfsTunnel.cs         WebSocket tunnel client (auto-reconnects)
      LocalProxy.cs         Local HTTP/CONNECT proxy (port 8877)

server/                     Relay server (Node.js, Docker)
  server.js                 WebSocket proxy server
  package.json
  Dockerfile
  docker-compose.yml        nginx (TLS) + Node.js
  nginx/nginx.conf          TLS termination + cover page
  .env.example              Copy to .env and set AUTH_KEY
```

---

## How the obfuscation works

| Layer | What happens |
|---|---|
| **TLS (outer)** | nginx presents a real Let's Encrypt certificate for `746759743.xyz`. The TLS handshake is indistinguishable from any HTTPS site. |
| **WebSocket** | After TLS, the client upgrades to WebSocket (`GET /ws`). WebSocket traffic is common on the internet (chat apps, games, live dashboards). |
| **Cover page** | `GET /` returns a normal HTML page, so the domain looks live. |
| **Auth** | Requests without a matching `?key=` query parameter are rejected immediately. |
| **Multiplexing** | Many TCP streams (tabs, images, scripts) are multiplexed over one persistent WebSocket connection using a per-stream UUID. |
