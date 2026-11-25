# Bygger frontend med Node.js
FROM node:22-alpine AS build

WORKDIR /app

COPY frontend/package.json frontend/package-lock.json ./

RUN npm ci

COPY frontend/ ./

# Anger API-adressen vid produktionsbygget
ARG VITE_API_BASE_URL

RUN test -n "$VITE_API_BASE_URL" && npm run build

# Serverar byggresultatet med Nginx utan root-behörighet
FROM nginxinc/nginx-unprivileged:stable-alpine AS final

COPY frontend/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html

EXPOSE 8080