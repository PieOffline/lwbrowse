# SERVER_SETUP.md — Pi 5 relay server setup guide

This guide walks through setting up the LwBrowse relay server on a **Raspberry Pi 5**
running Raspberry Pi OS (Bookworm, 64-bit).  Hand this file to your AI assistant of
choice for a detailed walk-through of any step.

---

## What you will have at the end

- Docker + Docker Compose running on the Pi
- A **TLS certificate** from Let's Encrypt for `746759743.xyz`
- The **LwBrowse relay** (`server.js`) behind nginx, reachable at `wss://746759743.xyz/ws`
- The relay auto-restarts on reboot

---

## Prerequisites

| Item | Details |
|---|---|
| Raspberry Pi 5 | 4 GB RAM is plenty |
| Raspberry Pi OS Bookworm 64-bit | `lsb_release -a` should show Debian 12 |
| Domain pointing at the Pi's public IP | `746759743.xyz` A-record → Pi WAN IP |
| Ports 80 and 443 open | Forward them in your router/firewall |
| SSH access to the Pi | Or keyboard + monitor |

> **DNS tip**: Check your domain points to the right IP with
> `dig +short 746759743.xyz` from any machine. The Pi must be reachable on ports
> 80 and 443 from the internet for Let's Encrypt to issue a certificate.

---

## Step 1 — Update the Pi

```bash
sudo apt update && sudo apt upgrade -y
sudo reboot
```

---

## Step 2 — Install Docker

The official Docker script works on Pi OS and handles the ARM64 architecture:

```bash
curl -fsSL https://get.docker.com | sudo sh
```

Add your user to the `docker` group so you don't need `sudo` every time:

```bash
sudo usermod -aG docker $USER
newgrp docker
```

Verify:

```bash
docker --version
docker compose version
```

---

## Step 3 — Install Certbot

```bash
sudo apt install -y certbot
```

---

## Step 4 — Obtain a TLS certificate

> **Important**: ports 80 and 443 must be forwarded to the Pi before running this.

Stop any process on port 80 first (there shouldn't be one on a fresh install):

```bash
sudo certbot certonly --standalone \
  -d 746759743.xyz \
  --agree-tos \
  --non-interactive \
  --email your@email.com
```

The certificates are saved to `/etc/letsencrypt/live/746759743.xyz/`.

### Automatic renewal

Certbot installs a systemd timer by default.  Verify with:

```bash
sudo systemctl status certbot.timer
```

After renewal, nginx must reload to pick up the new cert:

```bash
# Add this to /etc/letsencrypt/renewal-hooks/deploy/reload-nginx.sh
sudo tee /etc/letsencrypt/renewal-hooks/deploy/reload-nginx.sh > /dev/null << 'EOF'
#!/bin/sh
docker compose -f /home/pi/lwbrowse/server/docker-compose.yml exec nginx nginx -s reload
EOF
sudo chmod +x /etc/letsencrypt/renewal-hooks/deploy/reload-nginx.sh
```

---

## Step 5 — Clone the repository

```bash
cd ~
git clone https://github.com/PieOffline/lwbrowse.git
cd lwbrowse/server
```

---

## Step 6 — Configure the auth key

```bash
cp .env.example .env
```

Open `.env` in a text editor and replace the placeholder with a strong secret:

```bash
nano .env
```

```
AUTH_KEY=my-very-long-random-secret-key-here
```

> **Keep this key safe.** Anyone with it can route their traffic through your Pi.
> Use a password manager or `openssl rand -hex 32` to generate a strong value.

---

## Step 7 — Start the server

```bash
docker compose up -d
```

Docker will:
1. Build the Node.js relay image
2. Pull the nginx image
3. Start both containers

Check they are running:

```bash
docker compose ps
```

Expected output:
```
NAME                    STATUS          PORTS
server-lwbrowse-server-1   Up             (internal)
server-nginx-1             Up             0.0.0.0:80->80/tcp, 0.0.0.0:443->443/tcp
```

### Smoke test

From any machine with `curl`:

```bash
# Should return an HTML page
curl -i https://746759743.xyz/

# Should return HTTP 101 Switching Protocols (or 400 Bad Request without a WS client)
curl -i --header "Upgrade: websocket" \
        --header "Connection: Upgrade" \
        --header "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==" \
        --header "Sec-WebSocket-Version: 13" \
        "https://746759743.xyz/ws?key=YOUR_AUTH_KEY"
```

### View logs

```bash
docker compose logs -f
```

---

## Step 8 — Auto-start on reboot

Docker Compose services already have `restart: unless-stopped`, so they start
automatically after a reboot.  No extra steps needed.

Verify after a reboot:

```bash
sudo reboot
# ... reconnect via SSH ...
docker compose -f ~/lwbrowse/server/docker-compose.yml ps
```

---

## Step 9 — Configure LwBrowse on Windows

1. Open **LwBrowse**, click **⚙ Settings**
2. Set **Server WSS URL** → `wss://746759743.xyz/ws`
3. Set **Auth Key** → the value from your `.env` file
4. Click **Save**, then **restart LwBrowse**
5. The status bar should show **🟢 Tunnel connected**

---

## Troubleshooting

| Symptom | Fix |
|---|---|
| `certbot` fails with "connection refused" | Make sure port 80 is open and forwarded to the Pi |
| nginx container won't start | Check `docker compose logs nginx` — usually a certificate path issue |
| Status bar shows "Tunnel disconnected" | Check `docker compose logs lwbrowse-server`; verify AUTH_KEY matches |
| Pages load slowly | The WSS tunnel adds latency; try a wired Ethernet connection on the Pi |
| Certificate expired | Run `sudo certbot renew` manually; check the systemd timer is active |

---

## Security notes

- The `.env` file contains your `AUTH_KEY` — do **not** commit it to Git.
- nginx enforces TLS 1.2+ and strong ciphers.
- The Node.js server runs as a non-root user inside the container.
- Consider rate-limiting in nginx if the Pi is publicly accessible.
