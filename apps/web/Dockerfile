# The public entry point of a deployment: Caddy with the built dashboard.
#
# The build context is the REPOSITORY ROOT, because the Caddyfile is in infra/:
#   docker build -f apps/web/Dockerfile .

FROM node:22-alpine AS build
WORKDIR /src

COPY apps/web/package.json apps/web/package-lock.json ./
RUN npm ci

COPY apps/web/ ./
RUN npm run build

FROM caddy:2.11-alpine
COPY infra/caddy/Caddyfile /etc/caddy/Caddyfile
COPY --from=build /src/dist /srv
