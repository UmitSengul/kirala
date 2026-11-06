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
| P3 | Booking: saga, idempotency, outbox, iptal (P3a) | ✅ 57 test |
| P3b | Outbox yayıncısı (RabbitMQ) + `PendingPayment` reaper | ✅ 75 test |
| P5 | Payment servisi: authorize/capture/void/refund + kendi outbox'ı (P5-A) | ✅ 33 test |
| P5 | Booking → gerçek Payment: capture, iptalde tam iade (P5-B) | ✅ 83 test |
| P4 | Catalog `item.upserted` olayı + paylaşılan `Kirala.Messaging` yayıncısı (P4-A) | ✅ 64 test |
| P4 | Search tüketicisi: Mongo read model, inbox, DLQ + replay (P4-B) | ✅ 11 test |
| P4 | Arama API'si (`/api/search/items`) + compose smoke (P4-C) | ✅ 16 test |
| P6 | Booking JWT kimliği: `sub`, roller, sahiplik, token'lı smoke (P6-A) + çift issuer (P6-A2) | ✅ 94 test |
| P6 | BFF oturumu (Auth Code + PKCE), proxy, rezervasyon UI'ı (P6-B) | ✅ `auth-smoke` dev + compose |
| P6 | Servis kimliği: Booking → Payment client-credentials, `aud=payment-api`, rol `service` (P6-C1) | ✅ 44 Payment + 100 Booking testi |
| P6 | Servis kimliği: Booking → Availability gRPC, `aud=availability-api` (P6-C2) | ✅ 66 Availability + 103 Booking testi |
| P7 | Arama arayüzü: `/search`, gerçek form, sayfalama, 4 dil | ✅ canlı 8/8 AC |
| P8 | İç TLS: Booking → Availability gRPC (P8-A) | ✅ 297 test + canlı TLS/negatif kanıt |
| P8 | İç TLS: Booking → Payment HTTP (P8-B) | ✅ `payment-smoke` HTTPS/CA + yanlış-CA 503 |
| P9 | Küçük borçlar: sync uyarısı, secret kaynağı, test dokümanı | ✅ canlı iki secret kaynağı PASS |

**Kanıt:** `dotnet test Kirala.slnx` → **297/297** (Catalog 64 + Availability 66 + Payment 44 + Booking 103 + Messaging 4 + Search 16);
Booking, Payment (servis token'lı), Search ve `auth-smoke` (BFF, gerçek Keycloak formu) smoke'ları PASS; arama UI'ı canlıda doğrulandı (P7); outbox'lar canlıda RabbitMQ'ya yayınlanıyor, reaper eski `pending_payment` kayıtlarını topluyor. Ayrıntılı kayıt ve
olay günlüğü: `docs/projectstatus.md`.

Açık uçlar (bilinçli):
- `GetCalendar` yüzeyi `Unimplemented` — ekipman saat dilimi kaynağı (Catalog `time_zone`) yok (D-P2-3).
- Hold süresi Postgres'te; Redis yalnız hızlandırıcı olarak P2c'de (ADR-0006).
- Booking kimliği **Keycloak JWT `sub`** (P6-A): rezervasyon uçları Bearer token ister; BFF/tarayıcı akışı P6-B'de (borç #15 kapandı). Ödeme gerçek Payment servisi üzerinden (simüle sağlayıcı); fake port yalnız testlerde.
- Olaylar yayınlanıyor ve **Search** tüketiyor (inbox + DLQ); arama read model'i Mongo'da. Arama **UI'ı** henüz yok (P7).

## Yapı
```
docs/        mimari, kurallar, ADR, sözleşmeler, roller, AP, runbook, durum kaydı
specs/       spec şablonu ve dilim spec'leri (+ planlar)
src/         servisler: Catalog.Api, Availability.Api, Booking.Api, Contracts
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
docker build --network=host -f ../../src/Services/Availability/Availability.Api/Dockerfile -t kirala-availability ../..
docker build --network=host -f ../../src/Services/Booking/Booking.Api/Dockerfile -t kirala-booking ../..
docker build --network=host -f ../../frontend/Dockerfile -t kirala-web ../../frontend
docker compose -f compose.yaml --profile single up -d

# Booking smoke (host portu 5082) — token'lı; önce keycloak-smoke
KC_URL=http://10.200.0.2:8081 KC_ADMIN_PASSWORD=change_me ../../scripts/keycloak-smoke.sh
KC_URL=http://10.200.0.2:8081 KC_ADMIN_PASSWORD=change_me BASE_URL=http://localhost:5082 ../../scripts/booking-smoke.sh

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
