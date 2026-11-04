# Kirala

Çok pazarlı (US, DE, TR, RU) ve çok dilli (en, de, tr, ru) ekipman kiralama platformu.

- **Backend:** .NET 10, minimal API, PostgreSQL, MongoDB, Redis, RabbitMQ/MassTransit, gRPC.
- **Frontend:** Next.js (App Router), TypeScript, Tailwind, Auth.js + Keycloak.
- **Altyapı:** Docker Compose (birincil), Podman (doğrulama), kind (laboratuvar), Nginx.
- **Pazarlar:** `us.` (USD), `de.` (EUR), `tr.` (TRY), `ru.` (RUB); dil yolu `/en`, `/de`, `/tr`, `/ru`.

## Durum
**P0 — temel ve sözleşmeler.** İş mantığı kodu P1'de başlar.

## Yapı
```
docs/        mimari, kurallar, ADR, sözleşmeler, roller, AP
specs/       spec şablonu ve dilim spec'leri
src/         servisler (P1'den itibaren)
tests/       servis testleri
frontend/    Next.js uygulaması (P1)
deploy/      compose ve k8s
infra/       nginx, keycloak, otel, k6
```

## Uzak geliştirme
Kod burada, container'lar desktop'ta: `docs/remote-dev.md` + `scripts/sync-desktop.sh`.

## Başlangıç
`AGENTS.md` → `docs/architecture.md` → `docs/agent-brief.md` sırasıyla oku.
