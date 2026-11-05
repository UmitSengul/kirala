# Kirala

Çok pazarlı (US, DE, TR, RU) ve çok dilli (en, de, tr, ru) ekipman kiralama platformu.

- **Backend:** .NET 10, minimal API, PostgreSQL, MongoDB, Redis, RabbitMQ/MassTransit, gRPC.
- **Frontend:** Next.js (App Router), TypeScript, Tailwind, Auth.js + Keycloak.
- **Altyapı:** Docker Compose (birincil), Podman (doğrulama), kind (laboratuvar), Nginx.
- **Pazarlar:** `us.` (USD), `de.` (EUR), `tr.` (TRY), `ru.` (RUB); dil yolu `/en`, `/de`, `/tr`, `/ru`.

## Durum

| Faz | Kapsam | Durum |
|---|---|---|
| P0 | Repo, mimari, ADR 0001–0006, sözleşmeler, compose, nginx, frontend kabuğu | ✅ |
| P1 | Catalog (liste, detay, görseller, kalıcılık), `/items` + sayfalama, edge alt alan adları, servisler compose'da | ✅ |
| P2 | Availability (hold, yarış, TTL, DST), gRPC yüzeyi, Keycloak realm | ✅ (takvim ucu P2c) |
| P3 | Catalog `vendor_id` (satıcı) | ✅ 61 test |
| P3 | Booking + saga + outbox | ⏳ P3a koşuyor (spec 0005) |

**Kanıt:** `./scripts/test.sh` → **107/107** (Catalog 61 + Availability 46). Ayrıntılı kayıt ve
olay günlüğü: `docs/projectstatus.md`.

Açık uçlar (bilinçli):
- `GetCalendar` yüzeyi `Unimplemented` — ekipman saat dilimi kaynağı (Catalog `time_zone`) yok (D-P2-3).
- Hold süresi Postgres'te; Redis yalnız hızlandırıcı olarak P2c'de (ADR-0006).

## Yapı
```
docs/        mimari, kurallar, ADR, sözleşmeler, roller, AP, runbook, durum kaydı
specs/       spec şablonu ve dilim spec'leri (+ planlar)
src/         servisler: Catalog.Api, Availability.Api (+ Booking.Api P3a'da), Contracts
tests/       servis testleri (Catalog.Tests, Availability.Tests, Booking.Tests)
frontend/    Next.js uygulaması
deploy/      compose (tek Postgres / bölünmüş)
infra/       nginx, keycloak
```

## Hızlı başlangıç (yerel)
```bash
# 1) Altyapı + servisler (kod desktop'ta ise orada)
cd deploy/compose && cp .env.example .env
# İmajlar host ağıyla derlenir (INC-27/28): Docker Desktop köprü ağında dış DNS yok.
docker build --network=host -f ../../src/Services/Catalog/Catalog.Api/Dockerfile -t kirala-catalog ../..
docker build --network=host -f ../../frontend/Dockerfile -t kirala-web ../../frontend
docker compose -f compose.yaml --profile single up -d

# 2) Edge
curl -s localhost:8080/healthz
curl -s -H 'Host: de.kirala.test' localhost:8080/de/items | head -5
```
Ayrıntı ve sorun giderme: `docs/runbook.md`.

## Uzak geliştirme
Kod burada, container'lar desktop'ta: `docs/remote-dev.md` + `scripts/sync-desktop.sh`.

## Başlangıç
`AGENTS.md` → `docs/architecture.md` → `docs/agent-brief.md` sırasıyla oku.
Durum ve geçmiş kararlar için: `docs/projectstatus.md`, `docs/decisions/`.
