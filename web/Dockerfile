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

# The same page with a mark that tells the app it is on a customer's own domain, where it shows that
# domain's status page. The Caddyfile serves it there. grep stops the build if the mark didn't land.
RUN sed 's|</head>|<meta name="pingwatch-custom-domain" content="1"></head>|' /srv/index.html > /srv/custom.html && grep -q pingwatch-custom-domain /srv/custom.html