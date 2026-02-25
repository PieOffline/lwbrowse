# syntax=docker/dockerfile:1
FROM node:20-alpine

WORKDIR /app

# Install dependencies first so Docker can cache this layer
COPY package.json package-lock.json* ./
RUN npm ci --omit=dev

COPY server.js .

# Expose the internal (non-TLS) WebSocket port.
# nginx handles TLS termination — see docker-compose.yml.
EXPOSE 8080

# Run as non-root for security
RUN addgroup -S lwbrowse && adduser -S lwbrowse -G lwbrowse
USER lwbrowse

CMD ["node", "server.js"]
