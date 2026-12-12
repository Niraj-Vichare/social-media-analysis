# syntax=docker/dockerfile:1
# Gateway image (ADR-0004): builds social-media-frontend and serves it with a non-root nginx that
# also proxies /api. Build context = repo root:  docker build -f gateway/Dockerfile .
# The root .dockerignore keeps node_modules, dist and any .env out of the context.

FROM node:22.24-alpine AS build
WORKDIR /app
# Install from the lockfile only (reproducible; fails if package.json and the lock disagree).
COPY social-media-frontend/package.json social-media-frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY social-media-frontend/ ./
# Non-secret build-time config only (TARGET_SPEC §7). Default: same-origin /api.
ARG VITE_API_BASE_URL=/api
ENV VITE_API_BASE_URL=${VITE_API_BASE_URL}
RUN npm run build

FROM nginxinc/nginx-unprivileged:1.30-alpine AS final
# Replace the stock config entirely (our nginx.conf does not include conf.d/).
COPY gateway/nginx.conf /etc/nginx/nginx.conf
COPY gateway/snippets/ /etc/nginx/snippets/
COPY --from=build /app/dist/ /usr/share/nginx/html/
# Image default user is nginx (UID 101); stated explicitly so the rule is visible.
USER 101
EXPOSE 8080
