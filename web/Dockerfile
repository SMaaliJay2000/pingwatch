# Build from the web folder:  docker build .
# Builds the app, then serves it with Caddy, which also forwards /api to the API.
FROM node:22-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
# Paddle's client-side token is made to be public. Empty means no checkout.
# VITE_API_URL stays unset, so the app calls /api/v1 on its own address.
ARG VITE_PADDLE_CLIENT_TOKEN=
RUN VITE_PADDLE_CLIENT_TOKEN="$VITE_PADDLE_CLIENT_TOKEN" npm run build

FROM caddy:2-alpine
COPY Caddyfile /etc/caddy/Caddyfile
COPY --from=build /app/dist /srv