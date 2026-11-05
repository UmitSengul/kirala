# Paket P3-A2 — Booking yüzeyi + gerçek istemciler + compose

> Şablon: `docs/agent-brief.md`. Kararlar: `specs/plans/0005-plan.md` (D-P3-2, D-P3-4, D-P3-10).
> **Bağımlılık: A1 merge edilmiş olmalı.** Bu paket çekirdek akışı yeniden yazmaz; yüzey + gerçek istemcileri ekler.

## 1. Rol ve kapsam
- **Rol:** Developer.
- **Görev:** `specs/0005-booking.md` AC-10, AC-14, AC-15 (AC-9'un HTTP yüzeyi de burada tekrar doğrulanır) + compose/Dockerfile/smoke.
- **Yazma izni:** `src/Services/Booking/`, `tests/Booking.Tests/`, `Kirala.slnx`, `deploy/compose/compose.yaml`, `scripts/booking-smoke.sh`.
- **Okuma:** A1 kodu (özellikle `BookingService`, portlar), spec 0005, plan 0005, `docs/conventions.md`, `docs/contracts/openapi/booking.yaml`, `src/Services/Catalog/Catalog.Api/Items/ItemsEndpoints.cs`, `tests/Availability.Tests/GrpcSurfaceTests.cs` (gerçek kanal deseni), `src/Services/Availability/Availability.Api/Grpc/DeadlineInterceptor.cs`.

## 2. Yapılacak
1. **HTTP yüzeyi** (`Booking/BookingEndpoints.cs`, `Booking/Problems.cs`):
   - `POST /api/bookings` → `201` + `Location`; replay → `200`.
   - `GET /api/bookings/{id}` → `200 | 404`.
   - `POST /api/bookings/{id}/cancel` → `200 | 404 | 409`.
   - **Doğrulama sırası sabit:** pazar → müşteri → idempotency → gövde → iş kuralı. Testler bu sıraya dayanır.
   - Hata gövdesi RFC 7807 + `code` + `errors`; yığın izi yok.
2. **Gerçek istemciler** (`Booking/Clients/`):
   - `CatalogHttpClient`: `GET {Catalog:BaseUrl}/api/items/{id}` + `X-Market`; `404 → null`; 5xx/timeout → `CatalogUnavailableException`; 3 sn.
   - `AvailabilityGrpcGateway`: `Grpc.Net.Client` (P2'de onaylı, **yeni paket yok**), `CreateHold/ReleaseHold/ConfirmHold/CancelReservation`; her çağrıda deadline 2 sn; `ALREADY_EXISTS → AlreadyExists`, `NOT_FOUND → HoldNotFound`, deadline/RpcException → `Unavailable`.
   - `IPaymentGateway`: `fake` (Development) dışında `unavailable`; gerçek ödeme P4.
3. **Compose:** `booking` servisi — `ConnectionStrings__Booking` (`postgres:5432/booking`, rol `booking`), `MigrateOnStartup: "true"`, `ASPNETCORE_ENVIRONMENT: Development`, `Payments__Mode: fake`, `Catalog__BaseUrl: http://catalog:8080`, `Availability__GrpcAddress: http://availability:8080`; `depends_on` postgres/catalog/availability healthy. `Dockerfile` Availability'ninkinin kopyası.
4. **Smoke:** `scripts/booking-smoke.sh` (curl: create → 201, aynı anahtar → 200 aynı id, çakışan aralık → 409, cancel → 200, GET → 200 `Cancelled`).

## 3. Hata eşlemesi (bağlayıcı)
| Kod | HTTP |
|---|---|
| `market.required`, `market.unknown`, `request.invalid`, `period.invalid`, `period.in_past` | 400 |
| `booking.not_found`, `item.not_found` | 404 |
| `availability.conflict`, `payment.declined`, `hold.expired`, `idempotency.conflict`, `booking.invalid_transition`, `booking.cancel_window_closed` | 409 |
| `catalog.unavailable`, `availability.unavailable`, `payment.unavailable` | 503 |

## 4. Test gereksinimleri
- AC-9: iki müşteri; `GET`/`cancel` başkasınınki → `404`, gövdede varlık sızdırmayan `booking.not_found`.
- AC-10: teori — `Idempotency-Key` yok/`""`/uuid değil; `X-Customer-Id` yok/`""`/uuid değil; `X-Market` yok/`XX`; doğrulama sırası testi (pazar hatası varken müşteri hatası dönmez).
- AC-14: **gerçek** Catalog TestServer (`WebApplicationFactory<Catalog.Api.Program>`, kendi geçici DB'si) + `X-Market: DE` + US item → `404 item.not_found`. Katalog düşükken (`Catalog:BaseUrl` ölü port) → `503 catalog.unavailable`.
- AC-15: **gerçek** Availability gRPC sunucusu (in-process `WebApplicationFactory<Availability.Api.Program>` + `GrpcChannel.ForAddress(server.CreateHandler())`, kendi geçici DB'si) üzerinden `CreateHold` gerçekten `holds` tablosuna yazılır; Booking satırı `Confirmed`, `holds` satırı `confirmed`. **İptal de gerçek yoldan:** `POST /{id}/cancel` → `CancelReservation` → `holds.status = cancelled` ve `CheckAvailability` yeniden `true` (P3-D sözleşmesi; fake ile geçiştirme).
- Testler `KIRALA_TEST_DB` kullanır; her servis kendi geçici DB'sini açar (`booking_test_*`, `availability_test_*`, `catalog_test_*`).

## 5. Kapılar
```bash
dotnet build src/Services/Booking/Booking.Api/Booking.Api.csproj
dotnet test tests/Booking.Tests/Booking.Tests.csproj -v q --nologo
```
Desktop'ta: `docker compose -f deploy/compose/compose.yaml up -d --build` (imajlar `docker build --network=host` ile önceden derlenir, INC-27/28), `booking` healthy, `scripts/booking-smoke.sh` yeşil. Komut çıktılarını rapora yapıştır.
`docs/` ve `specs/` düzenlenmez (runbook/README güncellemesini lead yapar).

## 6. Durma koşulları (Kural 0)
A1'de eksik/çelişkili davranış, gerçek istemci için yeni paket ihtiyacı, compose'da sır gereksinimi, kapsam dışı dosya → **dur ve sor** (en fazla 3 soru).

## 7. Rapor
```
Değişen dosyalar:
AC↔test:
build:
test:
Compose/smoke:
Açık sorular/riskler:
```
