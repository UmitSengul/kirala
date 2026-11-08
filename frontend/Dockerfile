# syntax=docker/dockerfile:1
# Bağlam: frontend/ dizini (standalone çıktı, next start yerine node server.js).
FROM node:22-alpine AS deps
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci

FROM node:22-alpine AS build
WORKDIR /app
ENV NEXT_TELEMETRY_DISABLED=1
COPY --from=deps /app/node_modules ./node_modules
COPY . .
# VPS path yayını: basePath derleme anında gömülür (boş = kök).
ARG NEXT_PUBLIC_BASE_PATH=
ENV NEXT_PUBLIC_BASE_PATH=$NEXT_PUBLIC_BASE_PATH
# CATALOG_API_URL derleme anında gerekmez: sayfalar istek anında fetch eder.
RUN npm run build

FROM node:22-alpine AS runtime
WORKDIR /app
ENV NODE_ENV=production \
    NEXT_TELEMETRY_DISABLED=1 \
    PORT=3000 \
    HOSTNAME=0.0.0.0

COPY --from=build /app/.next/standalone ./
COPY --from=build /app/.next/static ./.next/static
COPY --from=build /app/public ./public

EXPOSE 3000

# Alpine'de busybox nc var; API'ye bağımlı olmayan TCP kontrolü.
HEALTHCHECK --interval=10s --timeout=3s --start-period=20s --retries=6 \
    CMD nc -z 127.0.0.1 3000

CMD ["node", "server.js"]
